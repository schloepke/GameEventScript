// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

private let partIdKeys = ["part", "root"]
private let rootIdKeys = ["root"]

// Keys of a state cache: type and identity as handle equality has them, the carried version and the projection.
struct GesHandleStateComparer: Hashable {
    let handle: GesHandle

    init(_ handle: GesHandle) { self.handle = handle }

    static func == (left: Self, right: Self) -> Bool {
        left.handle == right.handle && GesHandleStates.versionEquals(left.handle.version, right.handle.version) && left.handle.projection.utf8.elementsEqual(right.handle.projection.utf8)
    }

    func hash(into hasher: inout Hasher) { handle.hash(into: &hasher) }
}

// The answers a message's `resolved` arguments received before its handlers ran (specs/HostRuntime.md#resolved-arguments):
// the states by handle and view in answer order, and by object whether it was answered missing.
final class GesHeldSnapshot {
    private(set) var states: [(handle: GesHandle, state: GesHandleState)] = []
    private var stateIndexes: [GesHandleStateComparer: Int] = [:]
    private(set) var missing: [GesHandle: Bool] = [:]
    // The failure of each handle whose resolver failed or answered invalidly; such a handle also counts as missing.
    private var failed: [GesHandle: GesDiagnostic] = [:]
    // The same for the types whose resolver keeps several views, by handle and view.
    private var views: [View: (missing: Bool, failure: GesDiagnostic?)] = [:]

    private struct View: Hashable {
        let handle: GesHandle
        let projection: String

        init(_ handle: GesHandle) {
            self.handle = handle
            projection = handle.projection
        }
    }

    func add(_ binding: GesHandleBinding, _ handle: GesHandle, _ state: GesHandleState) {
        let key = GesHandleStateComparer(handle)
        if let index = stateIndexes[key] {
            states[index] = (handle, state)
        } else {
            stateIndexes[key] = states.count
            states.append((handle, state))
        }
        if binding.hasViews { views[View(handle)] = (state.state.isNothing, nil) } else { missing[handle] = state.state.isNothing }
    }

    func fail(_ binding: GesHandleBinding, _ handle: GesHandle, _ diagnostic: GesDiagnostic) {
        if binding.hasViews {
            views[View(handle)] = (true, diagnostic)
            return
        }
        failed[handle] = diagnostic
        missing[handle] = true
    }

    // Whether the object was answered missing, in the handle's view where the resolver keeps several, with the failure; nil
    // when the snapshot does not hold it.
    func find(_ handle: GesHandle) -> (missing: Bool, failure: GesDiagnostic?)? {
        if !views.isEmpty, let view = views[View(handle)] { return view }
        guard let absent = missing[handle] else { return nil }
        return (absent, absent ? failed[handle] : nil)
    }

    // Drops the states of an entry a commit wrote: the plain read and, for a revision of 0 or more, that revision's read.
    func forget(_ key: GesHandle, _ revision: Int64) {
        let plain = GesHandleStateComparer(key)
        let versioned = revision >= 0 ? GesHandleStateComparer(key.withView(.integer(revision), "")) : nil
        // The views of the entry through projections go too: a write can change what they hold and whether it passes their rules.
        let viewed = states.contains { !$0.handle.projection.isEmpty && $0.handle == key }
        if !viewed && stateIndexes[plain] == nil && (versioned == nil || stateIndexes[versioned!] == nil) { return }
        states.removeAll { entry in
            if !entry.handle.projection.isEmpty && entry.handle == key { return true }
            let comparer = GesHandleStateComparer(entry.handle)
            return comparer == plain || comparer == versioned
        }
        stateIndexes.removeAll(keepingCapacity: true)
        for index in 0..<states.count { stateIndexes[GesHandleStateComparer(states[index].handle)] = index }
    }

    // Drops whether an entry a commit inserted or removed was answered missing.
    func forgetMissing(_ key: GesHandle) { missing[key] = nil }
}

// Handle members, type checks and lazy state reads (specs/Language.md#handles, specs/HostRuntime.md#handles).
extension GesVirtualMachine {
    // The cache of the reads of a type; none for one of which a function call holds changes.
    private func cacheOf(_ binding: GesHandleBinding) -> GesHandleCache? { binding.isStaged ? nil : handleCache }

    // Has the call read an entry its block changed as the block left it. `revision` is what it read before, or -1.
    func stage(_ store: GesInternalStore, _ key: GesHandle, _ revision: Int64, _ structural: Bool) {
        let name = store.type.name
        if staged?[name] == nil, let binding = linked!.handleResolvers?[name] {
            let made = store.stagedBinding ?? GesHandleBinding(type: binding.type, resolver: GesStagedSource(storage, store, binding.resolver), kind: binding.kind)
            store.stagedBinding = made
            if staged == nil { staged = [name: made] } else { staged![name] = made }
        }
        forgetHandleState(key, revision, structural)
    }

    // Has the call read the committed stores again, after its commit.
    func endStaging() {
        if staged != nil { staged = nil }
        clearHandleStates()
    }

    func clearHandleStates() {
        if !runsCalls { handleCache?.endInvocation() } else if staged != nil { staged = nil }
        // Most invocations read no handle: one flag spares them the clearing of every cache on each dispatch.
        if !handleStateUsed { return }
        lastHandle = nil
        lastHandleState = GesHandleState(state: .nothing, version: .nothing)
        handleStateUsed = false
        if !handleStates.isEmpty { handleStates.removeAll(keepingCapacity: true) }
        if !handleLists.isEmpty { handleLists.removeAll(keepingCapacity: true) }
        handleListsCollected = false
        clearStoreHandles()
        endStoreEnumerations()
        heldSnapshot = nil
    }

    // Empties every state cache, for a host reset that clears the stores.
    func clearHandleCaches() { clearHandleStates() }

    // Drops what the running invocation and its message's snapshot hold of an entry a commit wrote, so later reads see
    // the committed state (specs/HostRuntime.md#storage). `revision` is the entry's revision before the commit, or -1
    // for a new entry; a structural change (an insert or a removal) also drops the cached handle lists of stores, and any
    // change ends the running enumerations of the entry's type.
    func forgetHandleState(_ key: GesHandle, _ revision: Int64, _ structural: Bool) {
        if structural { clearStoreHandles() }
        endStoreEnumerations(of: key.typeName)
        if !runsCalls { handleCache?.forget(key) }
        lastHandle = nil
        lastHandleState = GesHandleState(state: .nothing, version: .nothing)
        if !handleStates.isEmpty {
            // The views of the entry through projections go too: a write can change what they hold and whether it passes their rules.
            var views: [GesHandleStateComparer]?
            for known in handleStates.keys where !known.handle.projection.isEmpty && known.handle == key { views = (views ?? []) + [known] }
            if let views { for view in views { handleStates[view] = nil } }
            let plain = GesHandleStateComparer(key)
            if handleStates[plain] != nil || revision >= 0 {
                handleStates[plain] = nil
                if revision >= 0 { handleStates[GesHandleStateComparer(key.withView(.integer(revision), ""))] = nil }
            }
        }
        if let held = heldSnapshot {
            if !held.states.isEmpty { held.forget(key, revision) }
            if structural { held.forgetMissing(key) }
        }
    }

    // Seeds the invocation's state cache with the snapshot of the message it runs for (specs/HostRuntime.md#resolved-arguments).
    func seedHandleSnapshot(_ snapshot: GesHeldSnapshot?, context: GesContext) {
        if !runsCalls { handleCache?.beginInvocation() }
        guard let snapshot else { return }
        handleStateUsed = true
        handleContext = context
        heldSnapshot = snapshot
        for entry in snapshot.states { cacheHandleState(entry.handle, entry.state) }
    }

    // The parts of a handle type text `@Name`, `@Name(:P)`, `@Name~` or `@Name(:P)~`. The linked Program keeps them per string
    // constant (`GesLinkedProgram.handleTypeText(_:)`), so a handler's handle parameters, casts, tests and store reads compare
    // names without locating them in the text on every call (Doctrine-2, R9).
    struct HandleTypeText {
        let name: String
        let projection: String
        let versioned: Bool

        init(_ typeName: String) {
            let bytes = Array(typeName.utf8)
            versioned = bytes.last == UInt8(ascii: "~")
            let end = bytes.count - (versioned ? 1 : 0)
            let open = bytes.firstIndex(of: UInt8(ascii: "(")) ?? -1
            if open < 0 || open >= end {
                name = String(decoding: bytes[1..<end], as: UTF8.self)
                projection = ""
            } else {
                name = String(decoding: bytes[1..<open], as: UTF8.self)
                projection = String(decoding: bytes[min(open + 2, end - 1)..<(end - 1)], as: UTF8.self)
            }
        }

        var projected: Bool { !projection.isEmpty }

        func namesType(_ typeName: String) -> Bool { GesText.scalarEqual(typeName, name) }

        func namesProjection(_ projection: String) -> Bool { GesText.scalarEqual(projection, self.projection) }
    }

    // `@Name` matches a handle of that type with the full view, `@Name(:P)` one whose view is `P` or can narrow to it,
    // and `~` one that also carries a version.
    func isHandleType(_ value: GesValue, _ text: HandleTypeText) throws -> Bool {
        guard let handle = value.handleValue else { return false }
        if !text.namesType(handle.typeName) || text.versioned && !handle.hasVersion { return false }
        if !text.projected { return handle.projection.isEmpty }
        return try handle.projection.isEmpty || text.namesProjection(handle.projection) || canNarrow(handle, text.projection)
    }

    // Whether the host's type knows the handle's view and the projection, and the projection narrows the view.
    private func canNarrow(_ handle: GesHandle, _ projection: String) throws -> Bool {
        guard let binding = handleBinding(handle) else {
            try requireHost(handle)
            return false
        }
        guard let view = binding.type.findProjection(handle.projection), let target = binding.type.findProjection(projection) else { return false }
        return target.declaration.narrows(view.declaration)
    }

    // Ends a call without a host that reads what only a host knows of the handle.
    private func requireHost(_ handle: GesHandle) throws(GesRuntimeError) { if withoutHost { throw Self.needsHost(handle.description) } }

    private static func needsHost(_ symbol: String) -> GesRuntimeError {
        GesRuntimeError(diagnostic: .init(phase: .runtime, code: GesDiagnosticCodes.runtimeFunctionNeedsHost, message: "\(symbol) is read, which needs a host.", symbol: symbol))
    }

    // The binding of the handle's type; the last one found is kept for the reads that follow, of its Program.
    func handleBinding(_ handle: GesHandle) -> GesHandleBinding? {
        if let staged, let binding = staged[handle.typeName] { return binding }
        let program = linked!
        if let last = lastBinding, lastBindingProgram === program, GesText.scalarEqual(last.typeName, handle.typeName) { return last }
        guard let binding = program.handleResolvers?[handle.typeName] else { return nil }
        lastBindingProgram = program
        lastBinding = binding
        return binding
    }

    // A handle passing to a parameter or field of a projected type: an unpinned view drops the version, a pinned one
    // carries the projection's version (specs/Language.md#projections). Nothing when the version cannot be computed or
    // the object is outside a filtered view.
    func castHandleView(_ destination: Int, _ value: GesValue, _ handle: GesHandle, _ text: HandleTypeText) throws {
        if text.namesProjection(handle.projection) {
            setValue(destination, value)
            return
        }

        let projection = text.projection
        let binding = handleBinding(handle)
        if binding == nil { try requireHost(handle) }
        let target = binding?.type.findProjection(projection)
        // A filtered view holds only the objects that pass its rules, so passing to one reads the state.
        let filtered = target?.declaration.isFiltered == true
        var narrowed: GesHandle?
        if !text.versioned && !filtered {
            narrowed = handle.withView(.nothing, projection)
        } else if let binding, let target {
            if !filtered && binding.type.version != .gesHash {
                narrowed = handle.withView(handle.version, projection)
            } else {
                let state: GesHandleState
                if binding.hasViews && !handle.hasVersion {
                    state = try resolveHandleState(handle.withView(.nothing, projection))
                } else {
                    let wider = try resolveHandleState(handle)
                    state = wider.state.isNothing ? GesHandleState(state: .nothing, version: .nothing) : try narrowUncharged(binding.type, handle.withView(.nothing, projection), target, wider)
                }
                if !state.state.isNothing {
                    let version = !text.versioned ? GesValue.nothing : binding.type.version == .gesHash ? state.version : handle.version
                    let result = handle.withView(version, projection)
                    let key = GesHandleStateComparer(result)
                    if handleStates[key] == nil { handleStates[key] = state }
                    narrowed = result
                }
            }
        }

        if let narrowed { setValue(destination, .handle(narrowed)) } else { setNothing(destination) }
    }

    // A narrower view of a cached wider state, as the host derives it for itself: the projection and a content hash build
    // maps without charging the handler, and a lazy result charges this host when a script builds its map.
    func narrowUncharged(_ type: GesHandleType, _ handle: GesHandle, _ projection: GesSchema, _ wider: GesHandleState) throws -> GesHandleState {
        let budget = handleContext?.budget
        let running = budget?.suspendCharges() ?? false
        defer { budget?.resumeCharges(running) }
        let state = try GesHandleStates.narrow(type, handle, projection, wider, projectionPlans)
        targetState(state)
        return state
    }

    // A projection the host computes for a script, without charging the maps it builds.
    private func projectUncharged(_ projection: GesResolvedDeclaration, _ state: GesValue) throws -> GesValue {
        let budget = handleContext?.budget
        let running = budget?.suspendCharges() ?? false
        defer { budget?.resumeCharges(running) }
        return try GesSchemaValues.project(projection, state, projectionPlans)
    }

    // A lazy state the invocation keeps charges this host's handler when a script builds its full map; a projected lazy
    // state charges through the state it projects (specs/HostRuntime.md#lazy-records).
    private func targetState(_ state: GesHandleState) {
        guard let budget = handleContext?.budget else { return }
        state.state.lazyRecord?.target(budget.lazyTarget)
        state.full.lazyRecord?.target(budget.lazyTarget)
    }

    // Reads a member of a handle: the meta members `@...` read the identity and the local view without a state read
    // (specs/Language.md#handle-meta-members), every other member reads the resolved state. A constant member name (`keyIndex` of
    // the string pool) reads a lazy state by the field index the linked Program caches per name and shape; a dynamic one
    // reads by name. Neither builds a lazy state's map (specs/HostRuntime.md#lazy-records).
    func readHandleMember(_ destination: Int, _ key: String, _ handle: GesHandle, keyIndex: Int = -1) throws {
        if key.utf8.count > 1 && key.utf8.first == UInt8(ascii: "@") {
            try readHandleMetaMember(destination, key, handle)
            return
        }

        let state = try resolveHandleState(handle).state
        if keyIndex >= 0, let lazy = state.lazyRecord {
            let index = linked!.memberIndex(UInt16(keyIndex), lazy.shape)
            if index < 0 { setNothing(destination) } else { setValue(destination, lazy.readField(index)) }
            return
        }
        setValue(destination, state.borrowedMapEntry(key, linked!.keyPlaces + (ip - 1)) ?? .nothing)
    }

    private func readHandleMetaMember(_ destination: Int, _ key: String, _ handle: GesHandle) throws {
        switch key {
        // `@id` of a type with a part reads part and root; of a type with a root and without a part, which holds its
        // root's id as its own, only the root; otherwise the plain id. `@rootId` is `@id` of a statically known type with
        // a root. The id of several values of a type the host knows reads as its value.
        case "@id", "@rootId":
            let type = handleBinding(handle)?.type
            // An id of several values is spelled as JSON, which only the host's type turns into its values.
            if withoutHost, handle.id.kind == .text, let first = handle.id.asText.utf8.first, first == UInt8(ascii: "[") || first == UInt8(ascii: "{"), linked!.declaredHandleType(handle.typeName) == nil { try requireHost(handle) }
            if handle.hasPart {
                setMap(destination, GesValueMap(canonicalKeys: partIdKeys, values: [handle.part, idOf(handle, type)]))
            } else if key == "@rootId" || type?.root != nil {
                setMap(destination, GesValueMap(canonicalKeys: rootIdKeys, values: [idOf(handle, type)]))
            } else if type?.idForm != nil {
                setValue(destination, idOf(handle, type))
            } else {
                setValue(destination, handle.id)
            }
            return
        case "@version":
            setValue(destination, handle.version)
            return
        case "@part":
            if handle.hasPart { setValue(destination, handle.part) } else { setNothing(destination) }
            return
        // Without a static type the root type is the one the host's type names, if it is known.
        case "@root":
            let keyed = handleBinding(handle)?.type ?? (withoutHost ? linked!.declaredHandleType(handle.typeName) : nil)
            if keyed == nil { try requireHost(handle) }
            if let rootType = keyed?.root { setRootHandle(destination, rootType.name, handle) } else { setNothing(destination) }
            return
        case "@cached":
            setBoolean(destination, try handleCached(handle))
            return
        case "@resolved":
            setBoolean(destination, try handleResolved(handle))
            return
        case "@missing":
            if let missing = try handleMissing(handle) { setBoolean(destination, missing) } else { setNothing(destination) }
            return
        default:
            break
        }

        // `@Root` names the statically known root type of an attached or keyed type.
        let second = key.utf8[key.utf8.index(after: key.utf8.startIndex)]
        if second >= UInt8(ascii: "A") && second <= UInt8(ascii: "Z") { setRootHandle(destination, String(key.unicodeScalars.dropFirst()), handle) } else { setNothing(destination) }
    }

    // The id of a handle, or of its root: for an id of several values (specs/Schemas.md#ids-of-several-values) the List or
    // Record its canonical text stands for, nothing for a text that is not canonical, which names no object; otherwise the
    // Number or Text itself.
    private func idOf(_ handle: GesHandle, _ type: GesHandleType?) -> GesValue {
        guard let type, let form = type.idForm else { return handle.id }
        guard type.takesId(handle), let value = try? form.value(handle.id.asText) else { return .nothing }
        return value
    }

    // The root's handle, from the root's id, without a version.
    private func setRootHandle(_ destination: Int, _ rootName: String, _ handle: GesHandle) {
        setValue(destination, .handle(GesHandle.fromWire(typeName: rootName, id: handle.id, version: .nothing, part: .nothing, isKeyed: false)))
    }

    // `h.@cached`: on an authoritative resolver whether the object exists, on a cache whether it holds the object, a state
    // of this message's snapshot included (specs/HostRuntime.md#resolver-authority).
    private func handleCached(_ handle: GesHandle) throws -> Bool {
        try requireHost(handle)
        if let missing = snapshotMissing(handle) { return !missing }
        guard let binding = handleBinding(handle) else { return false }
        if let contained = try resolverContains(binding, handle) { return contained }
        if binding.resolver.authority != .authoritative { return false }
        return try exists(binding, handle)
    }

    // `h.@resolved`: always on an authoritative resolver; on a cache for a handle of this message's snapshot and for a
    // pinned handle the cache holds in exactly that version.
    private func handleResolved(_ handle: GesHandle) throws -> Bool {
        try requireHost(handle)
        guard let binding = handleBinding(handle), binding.resolver.authority != .authoritative else { return true }
        if snapshotMissing(handle) != nil { return true }
        if !handle.hasVersion { return false }
        return try resolverContains(binding, handle) == true
    }

    // `h.@missing`: whether the object is missing where that is known, otherwise nothing.
    private func handleMissing(_ handle: GesHandle) throws -> Bool? {
        try requireHost(handle)
        if let missing = snapshotMissing(handle) { return missing }
        guard let binding = handleBinding(handle) else { return true }
        if binding.resolver.authority == .authoritative {
            if let contained = try resolverContains(binding, handle) { return !contained }
            return !(try exists(binding, handle))
        }
        if !handle.hasVersion { return nil }
        return try resolverContains(binding, handle) == true ? false : nil
    }

    // Whether this message's snapshot holds the object: false when it was resolved present, true when missing, nil when
    // the snapshot does not hold it.
    private func snapshotMissing(_ handle: GesHandle) -> Bool? { heldSnapshot?.find(handle)?.missing }

    // Whether a native source holds an entry, for a creation or removal watch that already holds: a read with the
    // invocation's party and states; nil when the entry is not visible. A failing source fails the handler.
    func sourceHolds(_ key: GesHandle) throws -> Bool? {
        guard let binding = handleBinding(key) else { return false }
        if let contained = try resolverContains(binding, key) { return contained }
        let state = try resolveHandleState(key)
        return state.notVisible ? nil : !state.state.isNothing
    }

    private func resolverContains(_ binding: GesHandleBinding, _ handle: GesHandle) throws -> Bool? {
        if !binding.type.takesId(handle) { return false }
        do {
            return try binding.resolver.contains(handle)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch {
            throw GesHandleStates.fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(handle.typeName) failed.", handle.description, error)
        }
    }

    // Whether an authoritative resolver's object exists: a type with state reads the full state, a type without state
    // lists its objects.
    private func exists(_ binding: GesHandleBinding, _ handle: GesHandle) throws -> Bool {
        if binding.type.hasState { return !(try resolveHandleState(handle.withView(.nothing, binding.hasViews ? handle.projection : "")).state.isNothing) }
        let handles: [GesHandle]?
        do {
            let root = binding.type.part == nil ? nil : GesHandle.fromWire(typeName: binding.type.root!.name, id: handle.id, version: .nothing, part: .nothing, isKeyed: false)
            handles = try binding.resolver.handles(root: root)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch {
            throw GesHandleStates.fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(handle.typeName) failed.", handle.description, error)
        }
        return handles?.contains(handle) ?? false
    }

    // `h as :State` gives the whole state of a handle with the full view, `h as :P` the state of a projection that is the
    // handle's view or narrows it; anything else is nothing.
    func tryCastHandleState(_ destination: Int, _ handle: GesHandle, _ typeName: String) throws -> Bool {
        try requireHost(handle)
        guard let binding = handleBinding(handle) else { return false }
        let type = binding.type
        if handle.projection.isEmpty && type.stateName == typeName {
            setValue(destination, try resolveHandleState(handle).state)
            return true
        }

        guard let target = type.findProjection(typeName) else { return false }
        let same = handle.projection == typeName
        if !same && !handle.projection.isEmpty {
            guard let view = type.findProjection(handle.projection), target.declaration.narrows(view.declaration) else { return false }
        }

        // A resolver with several views answers the projection itself; a pinned handle keeps the state of its version.
        if binding.hasViews && !handle.hasVersion && !same {
            setValue(destination, try resolveHandleState(handle.withView(.nothing, typeName)).state)
            return true
        }

        let wider = try resolveHandleState(handle)
        setValue(destination, same || wider.state.isNothing ? wider.state : try projectUncharged(target.declaration, wider.state))
        return true
    }

    // `c as :P` of a Record of a schema the projection P narrows: the Record of P with the taken fields, read along their
    // paths (specs/Language.md#projections). The projection comes from a handle type of the host whose state P narrows.
    func tryProjectRecord(_ destination: Int, _ value: GesValue, _ recordName: String, _ typeName: String) throws -> Bool {
        guard let resolvers = linked!.handleResolvers else {
            // Only a host knows the projections of its handle types.
            if withoutHost && !linked!.namesRecordType(typeName) { throw Self.needsHost(":" + typeName) }
            return false
        }
        for binding in resolvers.values {
            guard let target = binding.type.findProjection(typeName) else { continue }
            var source = target.declaration.source
            while let current = source {
                if current.name == recordName {
                    let projected: GesValue
                    do {
                        projected = try projectUncharged(target.declaration, value)
                    } catch is GesWireError {
                        projected = .nothing
                    }
                    if projected.isNothing { setInvalidCast(destination, value) } else { setValue(destination, projected) }
                    return true
                }
                source = current.source
            }
            return false
        }
        return false
    }

    // The state of the object through the handle's view, or nothing when it is missing or not visible; the first answer
    // of the invocation is reused, and a cached full state serves narrower views unless the resolver keeps several.
    func resolveHandleState(_ handle: GesHandle) throws -> GesHandleState {
        if handle === lastHandle { return lastHandleState }
        // The host's own checks, hashes and projections of an answer build maps without charging the handler.
        let budget = handleContext?.budget
        let running = budget?.suspendCharges() ?? false
        defer { budget?.resumeCharges(running) }
        let state = try resolveUncachedHandleState(handle)
        handleStateUsed = true
        lastHandle = handle
        lastHandleState = state
        return state
    }

    private func resolveUncachedHandleState(_ handle: GesHandle) throws -> GesHandleState {
        let key = GesHandleStateComparer(handle)
        if let cached = handleStates[key] { return cached }
        try requireHost(handle)
        // Without a resolver, which only a read without a static type reaches, the object reads as missing.
        guard let binding = handleBinding(handle) else { return GesHandleState(state: .nothing, version: .nothing) }
        // A type without state has nothing to read; its resolver only lists objects and answers refs.
        if !binding.hasState { return GesHandleState(state: .nothing, version: .nothing) }
        // An id of several values that is not spelled canonically names no entry, so it reads as missing.
        if binding.hasIdForm && !binding.type.takesId(handle) { return GesHandleStates.missingState }
        var projection: GesSchema?
        if !handle.projection.isEmpty {
            guard let found = binding.type.findProjection(handle.projection) else {
                throw GesRuntimeError(diagnostic: .init(phase: .runtime, code: GesDiagnosticCodes.runtimeInvalidHandleState, message: "@\(handle.typeName) has no projection :\(handle.projection).", symbol: handle.description))
            }
            projection = found
            if !binding.hasViews, let wider = cachedFull(handle) {
                let narrowed = try GesHandleStates.narrow(binding.type, handle, found, wider, projectionPlans)
                targetState(narrowed)
                handleStateUsed = true
                handleStates[key] = narrowed
                return narrowed
            }
        }

        let cache = cacheOf(binding)
        let held = cache?.find(binding, handle, handleParty)
        // A read of the version an earlier read without one picked up finds that state through the object the host holds.
        if handle.hasVersion, let held, let picked = handleStates[GesHandleStateComparer(held.handle)], GesHandleStates.versionEquals(picked.version, handle.version) {
            return picked
        }
        if try resolveBatch(binding, handle, projection) { return handleStates[key]! }

        // The first read of the invocation passes the version of a state the host holds; an unchanged answer keeps it, and
        // the entry only moves up in use order.
        let call = handleResolveCall
        let resolved = try GesHandleStates.resolve(binding, call, handle, projection, handleParty, modelChecks: modelChecks, held: held)
        let entry = if let held, call.isUnchanged { cache!.touch(held) } else { cache?.store(binding, handle, handleParty, resolved, held) }
        cacheHandleState(handle, resolved, entry, isOwn: binding.isOwn)
        return resolved
    }

    // A full state the invocation already read for the same object and version, or for the object without a version.
    private func cachedFull(_ handle: GesHandle) -> GesHandleState? {
        if let full = handleStates[GesHandleStateComparer(handle.withView(handle.version, ""))], !full.state.isNothing { return full }
        if handle.hasVersion, let full = handleStates[GesHandleStateComparer(handle.withView(.nothing, ""))], !full.state.isNothing { return full }
        return nil
    }

    // Caches a state for the invocation under the handle and the views it also answers; a state the host holds lends the
    // handles of the full view, so a later invocation adds them without allocating. The host's own storage (`isOwn`) gives the same
    // state again for the version it has, and a change makes the invocation forget both, so it needs no handle for the version.
    func cacheHandleState(_ handle: GesHandle, _ resolved: GesHandleState, _ held: GesHandleCache.Entry? = nil, isOwn: Bool = false) {
        handleStateUsed = true
        handleStates[GesHandleStateComparer(handle)] = resolved
        targetState(resolved)
        if resolved.notVisible { handleContext?.recordHandleNotVisible(handle.description) }
        // A read without a version picks up the resolved one, so a later read of that version sees the same state; a
        // state the host holds is found through its object instead, without a handle for the version.
        if !handle.hasVersion && !resolved.version.isNothing && held == nil && !isOwn { addState(handle.withView(resolved.version, handle.projection), resolved) }
        if resolved.full.isNothing { return }
        let full = GesHandleState(state: resolved.full, version: resolved.fullVersion)
        addState(held?.fullAlias ?? handle.withView(.nothing, ""), full)
        if !resolved.fullVersion.isNothing { addState(held?.fullAlias(resolved.fullVersion) ?? handle.withView(resolved.fullVersion, ""), full) }
    }

    // Adds a read to a batch with the version of a state the host holds.
    @discardableResult func addHandleCall(_ batch: GesHandleResolveBatch, _ binding: GesHandleBinding, _ handle: GesHandle, _ projection: GesSchema?) -> GesHandleResolveCall {
        batch.add(handle, binding.type, projection, handleParty, heldVersion: cacheOf(binding)?.find(binding, handle, handleParty)?.answerVersion ?? .nothing)
    }

    // Checks a batch call's answer and caches it for the invocation and the host.
    func cacheCheckedHandleState(_ binding: GesHandleBinding, _ call: GesHandleResolveCall) throws {
        let cache = cacheOf(binding)
        let held = cache?.find(binding, call.handle, handleParty)
        // The check's own maps never charge the handler.
        let budget = handleContext?.budget
        let running = budget?.suspendCharges() ?? false
        let checked = Result { try GesHandleStates.check(binding.type, call, modelChecks: modelChecks, held: held?.state) }
        budget?.resumeCharges(running)
        let state = try checked.get()
        cacheHandleState(call.handle, state, cache?.store(binding, call.handle, handleParty, state, held))
    }

    private func addState(_ handle: GesHandle, _ state: GesHandleState) {
        let key = GesHandleStateComparer(handle)
        if handleStates[key] == nil { handleStates[key] = state }
    }

    // Resolves the read handle together with the other uncached handles of its type, projection and part shape in a List of
    // the message, with the read's version rule (specs/HostRuntime.md#handles). False when no such List has another handle.
    private func resolveBatch(_ binding: GesHandleBinding, _ handle: GesHandle, _ projection: GesSchema?) throws -> Bool {
        if !handleListsCollected { collectHandleLists() }
        if handleLists.isEmpty { return false }
        for list in handleLists {
            let found = list.contains { element in
                guard let element = element.handleValue else { return false }
                return element == handle && (!handle.hasVersion || GesHandleStates.versionEquals(element.version, handle.version))
            }
            if !found { continue }
            let batch = handleResolveBatch
            defer {
                batch.end()
                handleBatchSeen.removeAll(keepingCapacity: true)
            }
            addHandleCall(batch, binding, handle, projection)
            handleBatchSeen.insert(GesHandleStateComparer(handle))
            for item in list {
                guard let element = item.handleValue, element.typeName == handle.typeName, GesText.scalarEqual(element.projection, handle.projection), element.hasPart == handle.hasPart else { continue }
                let other = element.withView(handle.hasVersion ? element.version : .nothing, handle.projection)
                let key = GesHandleStateComparer(other)
                if handleStates[key] != nil || !handleBatchSeen.insert(key).inserted || !binding.type.takesId(other) { continue }
                addHandleCall(batch, binding, other, projection)
            }

            if batch.count == 1 { return false }
            try GesHandleStates.resolveMany(binding, batch)
            for index in 0..<batch.count { try cacheCheckedHandleState(binding, batch[index]) }
            return true
        }
        return false
    }

    // Collects the Lists of the message's arguments, at any depth, that hold a handle.
    private func collectHandleLists() {
        handleStateUsed = true
        handleListsCollected = true
        guard let message = processingMessage else { return }
        var pending: [GesValue] = []
        // A handle itself is no List; only containers can hold one.
        for argument in message.arguments.values where argument.mayHoldHandle && argument.kind != .handle { pending.append(argument) }
        if pending.isEmpty { return }
        while let value = pending.popLast() {
            switch value.kind {
            case .list:
                let items = value.asList
                var holds = false
                for item in items {
                    if item.handleValue != nil { holds = true } else if item.mayHoldHandle { pending.append(item) }
                }
                if holds { handleLists.append(items) }
            case .message:
                for argument in value.messageValue!.arguments.values where argument.mayHoldHandle { pending.append(argument) }
            // A lazy Record holds handles only in its handle and nested fields; they are read without building its map.
            case .record where value.lazyRecord != nil:
                let lazy = value.lazyRecord!
                for (index, kind) in lazy.shape.fieldKinds.enumerated() where kind == .handle || kind == .nested {
                    let field = lazy.readField(index)
                    if field.mayHoldHandle { pending.append(field) }
                }
            case .map, .record:
                if let map = value.asMap {
                    for index in 0..<map.length where map.value(at: index).mayHoldHandle { pending.append(map.value(at: index)) }
                }
            case .nothing:
                pending.append(value.failureDetails)
            default:
                break
            }
        }
    }
}
