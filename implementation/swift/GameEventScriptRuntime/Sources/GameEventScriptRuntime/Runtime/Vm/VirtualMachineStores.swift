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

    // Keys of the per-invocation listing cache: the type and the root of the parts, absent for the whole store.
    struct StoreKey: Hashable {
        let type: String
        let root: GesHandle?
    }

    func clearStoreHandles() {
        if !storeHandles.isEmpty { storeHandles.removeAll(keepingCapacity: true) }
    }

    // The opcode handlers of the eight store reads; with the Iterate flag a read of keys, values or entries writes an
    // iterator that reads the store lazily (specs/Bytecode.md#store-reads).
    func executeCountStore(_ destination: Int, _ typeText: String) throws { try readStore(destination, typeText, .count, 0) }

    func executeKeysOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .keys, flags) }

    func executeValuesOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .values, flags) }

    func executeEntriesOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .entries, flags) }

    func executeCountParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue) throws { try readStoreParts(destination, typeText, rootValue, .count, 0) }

    func executeKeysOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .keys, flags) }

    func executeValuesOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .values, flags) }

    func executeEntriesOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .entries, flags) }

    func readStore(_ destination: Int, _ typeText: String, _ selector: StoreSelector, _ flags: UInt8) throws {
        guard let binding = storeBinding(typeText) else {
            setNothing(destination)
            return
        }

        try readStore(destination, binding, nil, selector, flags)
    }

    func readStoreParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ selector: StoreSelector, _ flags: UInt8) throws {
        // Only a handle of the root type names a root; any other value, like a type without a resolver, reads nothing.
        guard let binding = storeBinding(typeText), binding.type.part != nil, let rootType = binding.type.root, let given = rootValue.handleValue, !given.hasPart,
            given.typeName.utf8.elementsEqual(rootType.name.utf8)
        else {
            setNothing(destination)
            return
        }

        try readStore(destination, binding, given.withView(.nothing, ""), selector, flags)
    }

    private func readStore(_ destination: Int, _ binding: GesHandleBinding, _ root: GesHandle?, _ selector: StoreSelector, _ flags: UInt8) throws {
        if flags & storeIterateFlag == 0 {
            try writeStore(destination, binding, try listStoreHandles(binding, root, states: selector == .values || selector == .entries), selector)
            return
        }

        // A lazy read takes the handles once, then reads each state when the iteration reaches it; a source that
        // enumerates delivers each state with its handle, unless only the keys are read.
        var iterator: StoreIterator?
        let states = selector != .keys
        if states, storeHandles[StoreKey(type: binding.type.name, root: root)] == nil, let source = try GesHandleStates.enumerate(binding, root) {
            iterator = StoreIterator(self, binding, selector, root, nil, source)
        }
        if iterator == nil, let handles = try listStoreHandles(binding, root, states: states) { iterator = StoreIterator(self, binding, selector, root, handles, nil) }
        if let iterator { setIterator(destination, iterator) } else { setNothing(destination) }
    }

    private func storeBinding(_ typeText: String) -> GesHandleBinding? {
        guard let resolvers = linked!.handleResolvers else { return nil }
        return resolvers[String(typeText.unicodeScalars.dropFirst())]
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

        let states = try storeStates(binding, handles)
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
    private func listStoreHandles(_ binding: GesHandleBinding, _ root: GesHandle?, states: Bool) throws -> [GesHandle]? {
        let type = binding.type
        let key = StoreKey(type: type.name, root: root)
        if let cached = storeHandles[key] { return cached }
        var listed = states ? nil : try GesHandleStates.handles(binding, root)
        if listed == nil, let source = try GesHandleStates.enumerate(binding, root) {
            // An enumerating source lists its handles with their states; draining it caches both.
            let drain = StoreIterator(self, binding, .keys, root, nil, source)
            defer { drain.close() }
            while try drain.step() != nil {}
            return storeHandles[key]!
        }

        if states { listed = try GesHandleStates.handles(binding, root) }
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
                checked.append(handle.withView(.nothing, ""))
            }

            checked.sort { GesHandle.compare($0, $1) < 0 }
            for index in checked.indices.dropFirst() where checked[index] == checked[index - 1] {
                throw GesHandleStates.invalidHandles(type, "the handle \(checked[index]) twice")
            }
            handles = checked
        }

        storeHandles[key] = .some(handles)
        return handles
    }

    // The full state of the handle at `index`, resolving it with up to storeBatch uncached handles after it in one batch.
    fileprivate func storeState(_ binding: GesHandleBinding, _ handles: [GesHandle], at index: Int) throws -> GesValue {
        if let known = handleStates[GesHandleStateComparer(handles[index])] { return known.state }
        let batch = handleResolveBatch
        do {
            defer { batch.end() }
            var next = index
            while next < handles.count && batch.count < storeBatch {
                if handleStates[GesHandleStateComparer(handles[next])] == nil { _ = batch.add(handles[next], binding.type, nil, handleParty) }
                next += 1
            }
            try GesHandleStates.resolveMany(binding, batch)
            for call in 0..<batch.count { cacheHandleState(batch[call].handle, try GesHandleStates.check(binding.type, batch[call])) }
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
            cacheHandleState(handle, try GesHandleStates.check(binding.type, call))
        }

        return handleStates[GesHandleStateComparer(handle)]!.state
    }

    // The full states of the handles, nothing for a missing or invisible one; uncached ones resolve in one batch.
    private func storeStates(_ binding: GesHandleBinding, _ handles: [GesHandle]) throws -> [GesValue] {
        let batch = handleResolveBatch
        do {
            defer { batch.end() }
            for handle in handles where handleStates[GesHandleStateComparer(handle)] == nil {
                _ = batch.add(handle, binding.type, nil, handleParty)
            }
            if batch.count > 0 {
                try GesHandleStates.resolveMany(binding, batch)
                for index in 0..<batch.count { cacheHandleState(batch[index].handle, try GesHandleStates.check(binding.type, batch[index])) }
            }
        }

        return handles.map { handleStates[GesHandleStateComparer($0)]!.state }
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
// reached together with the next uncached ones, or over an enumerating source, whose handles it checks to ascend
// strictly in key order and records for the invocation once complete. Iterator steps cannot throw, so a fault raises the
// VM's error, which stops the handler before its next instruction.
private final class StoreIterator: GesIterator {
    private unowned let vm: GesVirtualMachine
    private let binding: GesHandleBinding
    private let selector: GesVirtualMachine.StoreSelector
    private let root: GesHandle?
    private let handles: [GesHandle]?
    private var source: AnyIterator<(handle: GesHandle, state: GesValue)>?
    private var listed: [GesHandle] = []
    private var index = 0

    init(_ vm: GesVirtualMachine, _ binding: GesHandleBinding, _ selector: GesVirtualMachine.StoreSelector, _ root: GesHandle?, _ handles: [GesHandle]?, _ source: AnyIterator<(handle: GesHandle, state: GesValue)>?) {
        self.vm = vm
        self.binding = binding
        self.selector = selector
        self.root = root
        self.handles = handles
        self.source = source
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
        if let handles {
            if index >= handles.count { return nil }
            let handle = handles[index]
            let state = selector == .keys ? GesValue.nothing : try vm.storeState(binding, handles, at: index)
            index += 1
            return storeElement(selector, handle, state)
        }

        guard let current = source else { return nil }
        guard let (given, delivered) = current.next() else {
            vm.storeHandles[GesVirtualMachine.StoreKey(type: binding.type.name, root: root)] = .some(listed)
            close()
            return nil
        }

        let type = binding.type
        if !given.typeName.utf8.elementsEqual(type.name.utf8) || given.hasPart != (type.part != nil) {
            throw GesHandleStates.invalidHandles(type, "the handle \(given) of another type")
        }
        if let root, GesHandle.fromWire(typeName: root.typeName, id: given.id, version: .nothing, part: .nothing, isKeyed: false) != root {
            throw GesHandleStates.invalidHandles(type, "the handle \(given) of another root")
        }
        let plain = given.withView(.nothing, "")
        if let last = listed.last, GesHandle.compare(last, plain) >= 0 { throw GesHandleStates.invalidHandles(type, "the handle \(plain) out of key order") }
        listed.append(plain)
        return storeElement(selector, plain, try vm.storeStateDelivered(binding, given, plain, delivered))
    }

    override func close() {
        source = nil
        super.close()
    }
}
