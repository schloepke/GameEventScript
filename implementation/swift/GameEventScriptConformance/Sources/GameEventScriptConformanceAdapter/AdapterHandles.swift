// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime

// The per-case handle setup: the handle types the compiler and the host know, and the scripted resolver answers
// (specs/Conformance/MarkdownFormat.md#handle-setup).
struct AdapterHandles {
    private let store: Input
    private let waiters = ScriptedWaiters()
    // The states the sources hold apart from the scripted answers: what a host committed or a step reported; Nothing for a
    // removed entry. They answer reads in place of the scripted answers.
    private let states = ScriptedStates()

    private init(_ store: Input) { self.store = store }

    static func from(_ test: Input) -> AdapterHandles? { test["handles"].map(AdapterHandles.init) }

    static func validate(_ store: Input) throws {
        try Validation.fields(
            store,
            [
                "schemas", "hostSchemas", "resolvers", "answers", "refAnswers", "resolveRefs", "stores", "lists", "enumerable", "caches", "held", "access", "sources", "streams", "validators", "participants", "changeTimeoutMicroseconds",
                "compensationWindowMicroseconds", "routes",
            ]
        )
        try AdapterChanges.validate(store)
        _ = try parse(store.required("schemas"))
        guard let marks = try store.required("access").objectValue else { throw ConformanceExecutionError.invalidInput("Invalid access marks.") }
        for mark in marks { _ = try Self.access(mark.value.stringValue) }
        _ = try Validation.strings(store.required("sources"))
        _ = try Validation.strings(store.required("streams"))
        _ = try parse(store.required("hostSchemas"))
        let resolvers = try store.required("resolvers")
        if resolvers != .null { _ = try Validation.strings(resolvers) }
        for answer in try Validation.array(store.required("answers")) {
            try Validation.fields(answer, ["handle", "answer", "text", "version"])
            _ = try GesHandle(parsing: answer.text("handle"))
            try Validation.require(["document", "record", "missing", "notVisible", "fail", "pending", "stalled"].contains(try answer.text("answer")))
        }
        for answer in try Validation.array(store.required("refAnswers")) {
            try Validation.fields(answer, ["ref", "answer", "version"])
            try Validation.require(!(try GesHandle(parsing: answer.text("ref"))).ref.isNothing)
            try Validation.require(["version", "missing", "fail"].contains(try answer.text("answer")))
        }
        for reference in try Validation.strings(store.required("resolveRefs")) { _ = try GesHandle(parsing: reference) }
        for listing in try Validation.array(store.required("lists")) {
            try Validation.fields(listing, ["type", "root", "handles"])
            if try listing.required("root") != .null { _ = try GesHandle(parsing: listing.text("root")) }
            for handle in try Validation.strings(listing.required("handles")) { _ = try GesHandle(parsing: handle) }
        }
        for handle in try Validation.strings(store.required("held")) { _ = try GesHandle(parsing: handle) }
        _ = try Validation.strings(store.required("caches"))
        let enumerable = try store.required("enumerable")
        if enumerable != .null { _ = try Validation.strings(enumerable) }
        let stores = try store.required("stores")
        try Validation.require(stores == .null || stores.objectValue != nil)
    }

    // Gives the compiler the handle types the sources may name and, when the case says so, the types the host enumerates.
    func configure(_ builder: GesProgramBuilder) throws {
        let types = try Self.parse(store.required("schemas")).handleTypes
        let marks = try store.required("access").objectValue ?? []
        builder.withHandleTypes(types.filter { type in !marks.contains { $0.key == type.name } })
        for mark in marks {
            builder.withHandleTypes(types.filter { $0.name == mark.key }, access: try Self.access(mark.value.stringValue))
        }
        let enumerable = try store.required("enumerable")
        if enumerable != .null { builder.withEnumerableHandleTypes(try Validation.strings(enumerable)) }
    }

    // Registers a fresh scripted resolver for every selected type of the host store.
    func register(_ builder: GesHostBuilder) throws {
        let resolvers = try store.required("resolvers")
        let selected = resolvers == .null ? nil : Set(try Validation.strings(resolvers))
        var answers: [GesHandle: [Input]] = [:]
        for answer in try Validation.array(store.required("answers")) { answers[try GesHandle(parsing: answer.text("handle")), default: []].append(answer) }
        // A ref is part of the text form but not of handle equality, so ref answers are found by text.
        var refAnswers: [String: Input] = [:]
        for answer in try Validation.array(store.required("refAnswers")) { refAnswers[String(describing: try GesHandle(parsing: answer.text("ref")))] = answer }
        var lists: [StoreListKey: [GesHandle]] = [:]
        for listing in try Validation.array(store.required("lists")) {
            let root = try listing.required("root") == .null ? nil : try GesHandle(parsing: listing.text("root"))
            lists[StoreListKey(type: try listing.text("type"), root: root)] = try Validation.strings(listing.required("handles")).map { try GesHandle(parsing: $0) }
        }
        // A store read from the case's files answers for its own type in place of the scripted resolver.
        let set = try Self.parse(store.required("hostSchemas"))
        let storesInput = try store.required("stores")
        var stores: [String: GesStore] = [:]
        if storesInput != .null { for read in try SchemaApiObservations.readStores(set, storesInput) { stores[read.type.name] = read } }
        let shared = ScriptedAnswers(answers, refAnswers, lists)
        let caches = Set(try Validation.strings(store.required("caches")))
        // Handle equality ignores the version, so a pinned handle is held only in exactly the text form's version.
        let held = Set(try Validation.strings(store.required("held")).map { String(describing: try GesHandle(parsing: $0)) })
        let sources = Set(try Validation.strings(store.required("sources")))
        let streams = Set(try Validation.strings(store.required("streams")))
        let routed = Set((try store.required("routes").objectValue ?? []).map(\.key))
        for type in set.handleTypes {
            // Another host owns a routed type, so only a cache resolver may serve it here.
            if routed.contains(type.name) && !caches.contains(type.name) { continue }
            if let read = stores[type.name] {
                try builder.withHandleResolver(read, for: type)
            } else if sources.contains(type.name) {
                try builder.withHandleSource(ScriptedSource(ScriptedResolver(type.name, shared, nil, waiters, states, streams: streams.contains(type.name)), states), for: type)
            } else if selected?.contains(type.name) ?? true {
                try builder.withHandleResolver(ScriptedResolver(type.name, shared, caches.contains(type.name) ? held : nil, waiters, states, streams: streams.contains(type.name)), for: type)
            }
        }
    }

    // Checks one reported batch: each change names a handle, its kind and, unless removed, its record literal.
    static func validateReport(_ changes: Input) throws {
        let list = try Validation.array(changes)
        try Validation.require(!list.isEmpty)
        for change in list { _ = try Self.change(change) }
    }

    // Reports the batch to the host as one call and, once the host took it, makes the sources answer its states; a batch
    // the host rejects reports false and changes no state.
    func report(_ host: GameEventScriptHost, _ changes: Input) throws -> Bool {
        let batch = try Validation.array(changes).map(Self.change)
        do {
            try host.reportChanges(batch)
        } catch {
            return false
        }
        for change in batch { states.values[change.handle] = change.kind == .removed ? .nothing : change.state }
        return true
    }

    // Writes the proposed states an accepting participant applies and reports them to the host: an entry without a current
    // state is created, one without a proposed state removed.
    func apply(_ host: GameEventScriptHost, _ changes: [GesChangeEntry]) throws {
        let batch = changes.map { change in
            change.proposed.isNothing
                ? GesHandleChange(kind: .removed, handle: change.entry)
                : GesHandleChange(kind: change.current.isNothing ? .created : .changed, handle: change.entry, state: change.proposed)
        }
        try host.reportChanges(batch)
        for change in batch { states.values[change.handle] = change.kind == .removed ? .nothing : change.state }
    }

    // The change decisions of the setup, registered on the host builder.
    func registerChanges(_ builder: GesHostBuilder, _ changes: AdapterChanges) throws { try changes.register(builder, store, Self.parse(store.required("hostSchemas")).handleTypes) }

    private static func change(_ change: Input) throws -> GesHandleChange {
        try Validation.fields(change, ["handle", "kind"], optional: ["record"])
        let handle = try GesHandle(parsing: change.text("handle"))
        let kind: GesHandleChangeKind
        switch try change.text("kind") {
        case "created": kind = .created
        case "changed": kind = .changed
        case "removed": kind = .removed
        default: throw ConformanceExecutionError.invalidInput("Invalid reported change kind.")
        }
        guard change["record"] != nil else {
            try Validation.require(kind == .removed)
            return GesHandleChange(kind: kind, handle: handle)
        }
        try Validation.require(kind != .removed)
        guard let state = try GesValue(strictLiteral: try change.text("record")) else { throw ConformanceExecutionError.invalidInput("The reported record is no data literal.") }
        return GesHandleChange(kind: kind, handle: handle, state: state)
    }

    // Reports to the host that every answer given as pending has arrived; the host asks again at its next pump.
    func arrive() {
        for waiter in waiters.list { waiter.arrived() }
        waiters.list.removeAll()
    }

    // Resolves each scripted ref through the started host, in order: the returned handle or Nothing, or the failure.
    func resolveRefs(_ host: GameEventScriptHost) throws -> [[String: Any]] {
        try Validation.strings(store.required("resolveRefs")).map { text in
            do {
                let resolved = try host.resolveRef(GesHandle(parsing: text))
                return ["ref": text, "value": try RuntimeValues.encode(resolved.map { .handle($0) } ?? .nothing)]
            } catch let error as GesHandleError {
                return ["ref": text, "error": ["phase": "runtime", "code": error.code, "symbol": error.symbol]]
            }
        }
    }

    private static func access(_ mark: String?) throws -> GesHandleAccess {
        switch mark {
        case "writable": .writable
        case "acceptsChanges": .acceptsChanges
        case "readOnly": .readOnly
        default: throw ConformanceExecutionError.invalidInput("Invalid access mark.")
        }
    }

    private static func parse(_ schemas: Input) throws -> GesSchemaSet {
        try GesSchemaSet(sources: Validation.strings(schemas).enumerated().map { GesSchemaSource(name: "handles-\($0.offset + 1).gess", text: $0.element) })
    }
}

private struct ScriptedResolverError: Error, CustomStringConvertible {
    let description: String
}

private struct StoreListKey: Hashable {
    let type: String
    let root: GesHandle?
}

// The waiters of pending answers, kept until the next step reports them arrived.
private final class ScriptedWaiters {
    var list: [any GesHandleWaiter] = []
}

// The committed and reported states, which the resolvers and sources of all types share.
private final class ScriptedStates {
    var values: [GesHandle: GesValue] = [:]
}

// The case's answers, listings and read counts, which the resolvers of all types share.
private final class ScriptedAnswers {
    let answers: [GesHandle: [Input]]
    let refAnswers: [String: Input]
    let lists: [StoreListKey: [GesHandle]]
    var calls: [GesHandle: Int] = [:]

    init(_ answers: [GesHandle: [Input]], _ refAnswers: [String: Input], _ lists: [StoreListKey: [GesHandle]]) {
        self.answers = answers
        self.refAnswers = refAnswers
        self.lists = lists
    }
}

// Answers each object's reads in the authored order; the last answer repeats, and an object without one fails. Each
// resolver lists its own type's scripted handles. A cache resolver holds exactly the case's held handles; an
// authoritative one leaves contains to the host.
private final class ScriptedResolver: GesHandleResolver {
    private let type: String
    private let shared: ScriptedAnswers
    private let held: Set<String>?
    private let waiters: ScriptedWaiters
    private let states: ScriptedStates
    private let streams: Bool

    init(_ type: String, _ shared: ScriptedAnswers, _ held: Set<String>?, _ waiters: ScriptedWaiters, _ states: ScriptedStates, streams: Bool) {
        self.type = type
        self.shared = shared
        self.held = held
        self.waiters = waiters
        self.states = states
        self.streams = streams
    }

    // A cache when the case declares the type's resolver one, otherwise authoritative.
    var authority: GesHandleAuthority { held == nil ? .authoritative : .cache }

    // A cache holds the case's held handles in exactly their versions; an authoritative resolver answers through a state read.
    func contains(_ handle: GesHandle) throws -> Bool? { held.map { $0.contains(String(describing: handle)) } }

    // Lists the case's scripted handles of this type, or of one root's parts, as the committed and reported states changed
    // them; without a listing the type does not enumerate.
    func handles(root: GesHandle?) throws -> [GesHandle]? {
        guard let listed = shared.lists[StoreListKey(type: type, root: root)] else { return nil }
        var handles = listed.filter { states.values[$0].map { !$0.isNothing } ?? true }
        for (handle, state) in states.values where !state.isNothing && handle.typeName == type && !handles.contains(handle) {
            if let root { guard handle.hasPart && handle.id == root.id else { continue } } else if handle.hasPart { continue }
            handles.append(handle)
        }
        return handles
    }

    // Enumerates a streaming type's listed handles in key order, reading each state only when the host takes it: a committed
    // or reported state, else the next scripted answer, a record or a skipped missing entry.
    func enumerate(root: GesHandle?) throws -> AnySequence<(handle: GesHandle, state: GesValue)>? {
        guard streams, let handles = try handles(root: root) else { return nil }
        let ordered = handles.sorted()
        return AnySequence { () -> AnyIterator<(handle: GesHandle, state: GesValue)> in
            var index = 0
            return AnyIterator {
                while index < ordered.count {
                    let handle = ordered[index]
                    index += 1
                    if let held = self.states.values[handle] {
                        if held.isNothing { continue }
                        return (handle, held)
                    }
                    do {
                        guard let entry = try self.stream(handle) else { continue }
                        return entry
                    } catch {
                        // The sequence cannot throw, so a failing answer yields an entry of another type, which ends the read
                        // with runtime.handleResolveFailed like the C# adapter's thrown error.
                        index = ordered.count
                        return (ScriptedResolver.failure, .nothing)
                    }
                }
                return nil
            }
        }
    }

    private static let failure = try! GesHandle(parsing: "@ScriptedFailure:0")

    // The next scripted answer of one streamed entry: its record, or nil for a missing one; any other answer fails.
    private func stream(_ handle: GesHandle) throws -> (handle: GesHandle, state: GesValue)? {
        let answer = try next(handle)
        let kind = try answer.text("answer")
        if kind == "missing" { return nil }
        if kind != "record" { throw ScriptedResolverError(description: "The case's source fails to enumerate \(handle).") }
        guard let record = try GesValue(strictLiteral: answer.text("text")) else { throw ConformanceExecutionError.invalidInput("The record answer is no data literal.") }
        let version = try answer.required("version")
        return (version == .null ? handle : try handle.withVersion(RuntimeValues.decode(version)), record)
    }

    // Answers one state read from the case's scripted answers; a pending answer fails outside a current read.
    func resolve(_ call: GesHandleResolveCall) throws {
        if try held(call) { return }
        let answer = try next(call.handle)
        if try ["pending", "stalled"].contains(answer.text("answer")) { throw ScriptedResolverError(description: "The case's pending answer for \(call.handle) is no state read.") }
        try Self.answer(call, answer)
    }

    // Answers the current reads of held messages; a pending answer keeps the waiter until the next step, a stalled one
    // never reports.
    func resolveCurrent(_ batch: GesHandleResolveBatch, waiter: any GesHandleWaiter) throws {
        for index in 0..<batch.count {
            let call = batch[index]
            if try held(call) { continue }
            let answer = try next(call.handle)
            let kind = try answer.text("answer")
            if kind != "pending" && kind != "stalled" {
                try Self.answer(call, answer)
                continue
            }
            try call.setPending()
            if kind == "pending" && !waiters.list.contains(where: { $0 === waiter }) { waiters.list.append(waiter) }
        }
    }

    // Answers from a committed or reported state in place of the scripted answers.
    private func held(_ call: GesHandleResolveCall) throws -> Bool {
        guard let state = states.values[call.handle] else { return false }
        if state.isNothing { try call.setMissing() } else { try call.setState(state) }
        return true
    }

    private func next(_ handle: GesHandle) throws -> Input {
        guard let list = shared.answers[handle] else { throw ScriptedResolverError(description: "The case has no answer for \(handle).") }
        let count = shared.calls[handle] ?? 0
        shared.calls[handle] = count + 1
        return list[min(count, list.count - 1)]
    }

    private static func answer(_ call: GesHandleResolveCall, _ answer: Input) throws {
        let handle = call.handle
        let version = try answer.required("version")
        let passed = version == .null ? GesValue.nothing : try RuntimeValues.decode(version)
        switch try answer.text("answer") {
        case "document":
            try call.setDocument(answer.text("text"), version: passed)
        case "record":
            guard let record = try GesValue(strictLiteral: answer.text("text")) else { throw ConformanceExecutionError.invalidInput("The record answer is no data literal.") }
            try call.setState(record, version: passed)
        case "missing":
            try call.setMissing()
        case "notVisible":
            try call.setNotVisible()
        default:
            throw ScriptedResolverError(description: "The case's resolver fails for \(handle).")
        }
    }

    // Answers a ref from the case's scripted ref answers; a ref without one fails.
    func resolveRef(_ handle: GesHandle) throws -> GesValue {
        guard let answer = shared.refAnswers[String(describing: handle)], try answer.text("answer") != "fail" else { throw ScriptedResolverError(description: "The case's resolver fails for \(handle).") }
        return try answer.text("answer") == "missing" ? .nothing : RuntimeValues.decode(answer.required("version"))
    }
}

// A writable source over the case's scripted answers: it keeps the states its host commits, which then answer reads in
// place of the scripted answers, a removed entry as missing.
private final class ScriptedSource: GesHandleSource {
    private let answers: ScriptedResolver
    private let states: ScriptedStates

    init(_ answers: ScriptedResolver, _ states: ScriptedStates) {
        self.answers = answers
        self.states = states
    }

    var authority: GesHandleAuthority { .authoritative }

    func handles(root: GesHandle?) throws -> [GesHandle]? { try answers.handles(root: root) }

    func enumerate(root: GesHandle?) throws -> AnySequence<(handle: GesHandle, state: GesValue)>? { try answers.enumerate(root: root) }

    func resolveRef(_ handle: GesHandle) throws -> GesValue { try answers.resolveRef(handle) }

    func resolve(_ call: GesHandleResolveCall) throws { try answers.resolve(call) }

    func commit(_ changes: [GesHandleChange]) throws {
        for change in changes { states.values[change.handle] = change.kind == .removed ? .nothing : change.state }
    }
}
