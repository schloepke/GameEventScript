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
    // What the store listeners heard and what the scripted sources read of their watches, in call order, for one phase.
    private let records = ScriptedRecords()
    // The handle texts the cache resolvers hold: the case's held handles and the initial states accepted subscriptions filled.
    private let held = ScriptedHeld()
    // The types whose cache resolver keeps several views (specs/HostRuntime.md#several-views).
    private let viewed = SharedViews()
    // The types the host owns through a store, a source or an authoritative resolver, with what reads them; the reader of
    // the change check (specs/HostRuntime.md#change-checks).
    let reader = OwnedReader()

    // The leases the host enforces with their traced policy and listener.
    private let leased = ScriptedLeases()

    private init(_ store: Input) { self.store = store }

    // The lease type a submitted request names its session for.
    var leaseType: GesHandleType? { leased.leases?.type }

    // Runs one step on the leases of the host; only the clock actions move time.
    func stepLeases(_ step: Input) throws -> Bool {
        guard let leases = leased.leases, let observed = leased.observed else { return false }
        try observed.step(leases, nil, step)
        return true
    }

    static func from(_ test: Input) -> AdapterHandles? { test["handles"].map(AdapterHandles.init) }

    static func validate(_ store: Input) throws {
        try Validation.fields(
            store,
            [
                "schemas", "hostSchemas", "resolvers", "answers", "refAnswers", "resolveRefs", "stores", "lists", "enumerable", "caches", "views", "held", "access", "sources", "storage", "streams", "validators", "participants",
                "changeTimeoutMicroseconds", "compensationWindowMicroseconds", "routes", "listeners", "leases", "commitWriter", "storeDocumentLimits",
            ]
        )
        try AdapterChanges.validate(store)
        _ = try SchemaApiObservations.documentLimits(store["storeDocumentLimits"])
        guard let listeners = try store.required("listeners").objectValue,
            listeners.allSatisfy({ item in item.value.arrayValue.map { !$0.isEmpty && $0.allSatisfy { ["record", "fail"].contains($0.stringValue) } } ?? false })
        else {
            throw ConformanceExecutionError.invalidInput("Invalid store listeners.")
        }
        let writes = try store.required("commitWriter")
        if writes != .null {
            let modes = try Validation.strings(writes)
            try Validation.require(!modes.isEmpty && modes.allSatisfy { ["write", "fail"].contains($0) })
        }
        _ = try parse(store.required("schemas"))
        guard let marks = try store.required("access").objectValue else { throw ConformanceExecutionError.invalidInput("Invalid access marks.") }
        for mark in marks { _ = try Self.access(mark.value.stringValue) }
        _ = try Validation.strings(store.required("sources"))
        _ = try Validation.strings(store.required("storage"))
        _ = try Validation.strings(store.required("streams"))
        _ = try parse(store.required("hostSchemas"))
        let resolvers = try store.required("resolvers")
        if resolvers != .null { _ = try Validation.strings(resolvers) }
        for answer in try Validation.array(store.required("answers")) {
            try Validation.fields(answer, ["handle", "answer", "text", "version"])
            _ = try GesHandle(parsing: answer.text("handle"))
            try Validation.require(["document", "record", "model", "missing", "notVisible", "unchanged", "fail", "pending", "stalled"].contains(try answer.text("answer")))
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
        guard let views = try store.required("views").objectValue else { throw ConformanceExecutionError.invalidInput("Invalid views.") }
        for type in views { _ = try ScriptedViews.parse(type.value) }
        let enumerable = try store.required("enumerable")
        if enumerable != .null { _ = try Validation.strings(enumerable) }
        let stores = try store.required("stores")
        try Validation.require(stores == .null || stores.objectValue != nil)
    }

    // Imports every handle type of the case's schemas and tells the compiler the access marks and, when the case says so, the types the
    // host enumerates.
    func configure(_ builder: GesProgramBuilder) throws {
        let schemas = try Self.parse(store.required("schemas"))
        ConformanceEnvironment.configure(builder, handles: schemas)
        for mark in try store.required("access").objectValue ?? [] { builder.withHandleAccess(try Self.access(mark.value.stringValue), for: [mark.key]) }
        let enumerable = try store.required("enumerable")
        if enumerable != .null { builder.withEnumerableHandleTypes(try Validation.strings(enumerable)) }
    }

    func configure(_ validator: GesScriptValidator) throws {
        let schemas = try Self.parse(store.required("schemas"))
        ConformanceEnvironment.configure(validator, handles: schemas)
        for mark in try store.required("access").objectValue ?? [] { validator.withHandleAccess(try Self.access(mark.value.stringValue), for: [mark.key]) }
        let enumerable = try store.required("enumerable")
        if enumerable != .null { validator.withEnumerableHandleTypes(try Validation.strings(enumerable)) }
    }

    // Registers a fresh scripted resolver for every selected type of the host store.
    func register(_ builder: GesHostBuilder, _ clock: any GesClock) throws {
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
        let shared = ScriptedAnswers(answers, refAnswers, lists, set)
        let caches = Set(try Validation.strings(store.required("caches")))
        // Handle equality ignores the version, so a pinned handle is held only in exactly the text form's version.
        held.handles = Set(try Validation.strings(store.required("held")).map { String(describing: try GesHandle(parsing: $0)) })
        let sources = Set(try Validation.strings(store.required("sources")))
        let storage = Set(try Validation.strings(store.required("storage")))
        let streams = Set(try Validation.strings(store.required("streams")))
        let routed = Set((try store.required("routes").objectValue ?? []).map(\.key))
        for type in set.handleTypes {
            if let setup = store["leases"], setup != .null, setup["type"]?.stringValue == type.name {
                let made = try LeaseObservations.make(type, clock, setup)
                (leased.leases, leased.observed) = (made.leases, made.observed)
                try builder.withLeases(made.leases)
                continue
            }
            // Another host owns a routed type, so only a cache resolver may serve it here.
            if routed.contains(type.name) && !caches.contains(type.name) { continue }
            if storage.contains(type.name) {
                try builder.withHandleStorage(type)
            } else if let views = try store.required("views")[type.name] {
                let resolver = try ScriptedViews(type, views)
                viewed.types[type.name] = resolver
                try builder.withHandleResolver(resolver, for: type)
            } else if let read = stores[type.name] {
                try builder.withHandleResolver(read, for: type)
                reader.owned[type.name] = (type, read)
            } else if sources.contains(type.name) {
                let source = ScriptedSource(ScriptedResolver(type.name, shared, nil, waiters, states, records, streams: streams.contains(type.name)), states)
                try builder.withHandleSource(source, for: type)
                reader.owned[type.name] = (type, source)
            } else if selected?.contains(type.name) ?? true {
                let resolver = ScriptedResolver(type.name, shared, caches.contains(type.name) ? held : nil, waiters, states, records, streams: streams.contains(type.name))
                try builder.withHandleResolver(resolver, for: type)
                reader.owned[type.name] = (type, resolver)
            }
        }
        for item in try store.required("listeners").objectValue ?? [] {
            for mode in item.value.arrayValue ?? [] { try builder.withStoreListener(RecordingListener(records, fail: mode.stringValue == "fail"), for: item.key) }
        }
        if let limits = try SchemaApiObservations.documentLimits(store["storeDocumentLimits"]) { builder.withStoreDocumentLimits(limits) }
        let writes = try store.required("commitWriter")
        if writes != .null { try builder.withCommitWriter(RecordingWriter(records, fails: try Validation.strings(writes).map { $0 == "fail" })) }
    }

    func clear() {
        records.storeChanges.removeAll()
        records.sourceWatches.removeAll()
        records.commits.removeAll()
        _ = leased.observed?.takeTrace()
    }

    func capture(_ observation: inout [String: Any]) {
        observation["storeChanges"] = records.storeChanges
        observation["sourceWatches"] = records.sourceWatches
        observation["leases"] = leased.observed?.takeTrace() ?? []
        observation["commits"] = records.commits
    }

    // Whether the host prints its storage as the commit writer printed it in its last call.
    func printsLastCommit(_ host: GameEventScriptHost) throws -> Bool {
        guard let printed = records.printed else { return false }
        return try host.printStores() == printed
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
        for change in batch {
            let state = change.kind == .removed ? GesValue.nothing : change.state
            if let views = views(change.handle.typeName) { views.set(change.projection, change.handle, state) } else { states.values[change.handle] = state }
        }
        return true
    }

    // Checks one accepted subscription: its target as `@Type`, `root <handle>` or a handle text, and the initial state it fills.
    static func validateAccept(_ accepted: Input) throws {
        try Validation.fields(accepted, ["target", "fill"], optional: ["projection"])
        _ = try target(accepted)
        for entry in try Validation.array(accepted.required("fill")) {
            try Validation.fields(entry, ["handle", "record"])
            _ = try GesHandle(parsing: entry.text("handle"))
            guard try GesValue(strictLiteral: entry.text("record")) != nil else { throw ConformanceExecutionError.invalidInput("The filled record is no data literal.") }
        }
    }

    // Fills the caches with an accepted subscription's initial state without reporting it, as a network applies an answer,
    // then reports the acceptance to the host.
    func accept(_ host: GameEventScriptHost, _ accepted: Input) throws -> Bool {
        for entry in try Validation.array(accepted.required("fill")) {
            let handle = try GesHandle(parsing: entry.text("handle"))
            let record = try GesValue(strictLiteral: entry.text("record"))!
            if let views = views(handle.typeName) {
                views.set(try Self.projection(accepted), handle, record)
                continue
            }
            held.handles.insert(String(describing: handle))
            states.values[handle] = record
        }
        return host.acceptSubscription(try Self.target(accepted))
    }

    // A target text `root <handle>` names a root's parts, one without a key a store; otherwise the handle names an entry.
    private static func target(_ accepted: Input) throws -> GesSubscriptionTarget {
        let text = try accepted.text("target")
        let projection = try projection(accepted)
        if text.hasPrefix("root ") { return try GesSubscriptionTarget.forHandle(GesHandle(parsing: String(text.dropFirst(5))), root: true, projection: projection) }
        if text.contains(":") { return try GesSubscriptionTarget.forHandle(GesHandle(parsing: text), root: false, projection: projection) }
        guard text.hasPrefix("@") else { throw ConformanceExecutionError.invalidInput("Invalid target.") }
        return try GesSubscriptionTarget.forStore(String(text.dropFirst()), projection: projection)
    }

    // The view a reported change or an accepted subscription names; none without the field.
    private static func projection(_ input: Input) throws -> String { try input["projection"] == nil ? "" : input.text("projection") }

    // The views of a type with several, for its route; nil for any other type.
    func views(_ typeName: String) -> ScriptedViews? { viewed.types[typeName] }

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
        try Validation.fields(change, ["handle", "kind"], optional: ["record", "projection"])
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
            return GesHandleChange(kind: kind, handle: handle, projection: try projection(change))
        }
        try Validation.require(kind != .removed)
        guard let state = try GesValue(strictLiteral: try change.text("record")) else { throw ConformanceExecutionError.invalidInput("The reported record is no data literal.") }
        return GesHandleChange(kind: kind, handle: handle, state: state, projection: try projection(change))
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
        case "cached": .cached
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

// A model answer (specs/Conformance/MarkdownFormat.md#handle-setup): the literal is the state as the host keeps it, which
// the host trusts, and the model's value is a lazy Record over a source of its fields, as a generated model's would be. A
// model names its schema through its type, so the adapter sets the schema of the answer it gives; the host reads it when it
// checks the answers of the resolve call, all of one handle type and view, before the resolver answers again.
private struct ScriptedModel: GesModel {
    nonisolated(unsafe) static var schema: (name: String, hash: UInt64) = ("", 0)
    static var schemaName: String { schema.name }
    static var schemaHash: UInt64 { schema.hash }

    let record: GesValue

    init(gesValue: GesValue) { record = gesValue }

    func toGesValue() -> GesValue { RecordForms.lazy(record) }

    func toStoredValue() -> GesValue { record }
}

// The leases of the host, created with its resolvers.
private final class ScriptedLeases {
    var leases: GesLeases?
    var observed: LeaseObservations?
}

// The waiters of pending answers, kept until the next step reports them arrived.
private final class ScriptedWaiters {
    var list: [any GesHandleWaiter] = []
}

// The handle texts the cache resolvers hold, which accepted subscriptions extend.
private final class ScriptedHeld {
    var handles: Set<String> = []
}

// The types with several views, which the routes and the resolvers share.
private final class SharedViews {
    var types: [String: ScriptedViews] = [:]
}

// A cache with several views of a type: each listed view holds the entries and states the case or its actions gave it, and
// a projection without a view of its own reads none. The state schema's name is the full state.
final class ScriptedViews: GesHandleResolver {
    private var entries: [String: [GesHandle: GesValue]]

    init(_ type: GesHandleType, _ views: Input) throws {
        entries = try Self.parse(views)
        if let full = entries.removeValue(forKey: type.stateName) { entries[""] = full }
    }

    static func parse(_ views: Input) throws -> [String: [GesHandle: GesValue]] {
        var parsed: [String: [GesHandle: GesValue]] = [:]
        for view in views.objectValue ?? [] {
            var entries: [GesHandle: GesValue] = [:]
            for entry in view.value.objectValue ?? [] {
                guard let state = try GesValue(strictLiteral: entry.value.stringValue ?? "") else { throw ConformanceExecutionError.invalidInput("The view's record is no data literal.") }
                entries[try GesHandle(parsing: entry.key)] = state
            }
            parsed[view.key] = entries
        }
        return parsed
    }

    // Whether a subscription that names this view has one, without a name the full state's or the only one.
    func lists(_ projection: String) -> Bool { entries[projection] != nil || projection.isEmpty && entries.count == 1 }

    func read(_ projection: String) -> String? { entries[projection] == nil ? nil : projection }

    func set(_ projection: String, _ handle: GesHandle, _ state: GesValue) { entries[projection]![handle] = state.isNothing ? nil : state }

    var authority: GesHandleAuthority { .cache }

    var hasViews: Bool { true }

    func contains(_ handle: GesHandle) throws -> Bool? { entries[handle.projection]?[handle] != nil }

    func handles(root: GesHandle?) throws -> [GesHandle]? { throw ScriptedResolverError(description: "A resolver with several views lists one of them.") }

    func handles(root: GesHandle?, projection: String) throws -> [GesHandle]? { entries[projection].map { Array($0.keys) } }

    func resolve(_ call: GesHandleResolveCall) throws {
        guard let view = entries[call.projection?.name ?? ""] else { return try call.setNotVisible() }
        if let state = view[call.handle] { try call.setState(state) } else { try call.setMissing() }
    }
}

// The committed and reported states, which the resolvers and sources of all types share.
private final class ScriptedStates {
    var values: [GesHandle: GesValue] = [:]
}

// What the store listeners heard, what the scripted sources read of their watches and what the commit writer got, in call
// order, with the writer's last print.
private final class ScriptedRecords {
    var storeChanges: [[String: Any]] = []
    var sourceWatches: [[String: Any]] = []
    var commits: [[String: Any]] = []
    var printed: String?
}

// The case's answers, listings and read counts, which the resolvers of all types share.
private final class ScriptedAnswers {
    let answers: [GesHandle: [Input]]
    let refAnswers: [String: Input]
    let lists: [StoreListKey: [GesHandle]]
    // The host's schemas, which name the schema hash of a model answer.
    let schemas: GesSchemaSet
    var calls: [GesHandle: Int] = [:]

    init(_ answers: [GesHandle: [Input]], _ refAnswers: [String: Input], _ lists: [StoreListKey: [GesHandle]], _ schemas: GesSchemaSet) {
        self.answers = answers
        self.refAnswers = refAnswers
        self.lists = lists
        self.schemas = schemas
    }
}

// Answers each object's reads in the authored order; the last answer repeats, and an object without one fails. Each
// resolver lists its own type's scripted handles. A cache resolver holds exactly the case's held handles; an
// authoritative one leaves contains to the host.
private final class ScriptedResolver: GesHandleResolver {
    private let type: String
    private let shared: ScriptedAnswers
    private let held: ScriptedHeld?
    private let waiters: ScriptedWaiters
    private let states: ScriptedStates
    private let records: ScriptedRecords
    private let streams: Bool

    init(_ type: String, _ shared: ScriptedAnswers, _ held: ScriptedHeld?, _ waiters: ScriptedWaiters, _ states: ScriptedStates, _ records: ScriptedRecords, streams: Bool) {
        self.type = type
        self.shared = shared
        self.held = held
        self.waiters = waiters
        self.states = states
        self.records = records
        self.streams = streams
    }

    // Records what the host reports as watched or subscribed of this type after a change of its watches.
    func watchesChanged(_ host: GameEventScriptHost) throws {
        let handles = nullable(host.watchedHandles(type)?.map { String(describing: $0) })
        records.sourceWatches.append(["type": type, "watched": host.isWatched(type), "handles": handles])
    }

    // A cache when the case declares the type's resolver one, otherwise authoritative.
    var authority: GesHandleAuthority { held == nil ? .authoritative : .cache }

    // A cache holds the case's held handles in exactly their versions; an authoritative resolver answers through a state read.
    func contains(_ handle: GesHandle) throws -> Bool? { held.map { $0.handles.contains(String(describing: handle)) } }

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
    func enumerate(root: GesHandle?) throws -> GesHandleEnumeration? {
        guard streams, let handles = try handles(root: root) else { return nil }
        let ordered = handles.sorted()
        var index = 0
        return GesHandleEnumeration { () throws -> (handle: GesHandle, state: GesValue)? in
            while index < ordered.count {
                let handle = ordered[index]
                index += 1
                if let held = self.states.values[handle] {
                    if held.isNothing { continue }
                    return (handle, held)
                }
                guard let entry = try self.stream(handle) else { continue }
                return entry
            }
            return nil
        }
    }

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
        try Self.answer(call, answer, shared.schemas)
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
                try Self.answer(call, answer, shared.schemas)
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

    private static func answer(_ call: GesHandleResolveCall, _ answer: Input, _ schemas: GesSchemaSet) throws {
        let handle = call.handle
        let version = try answer.required("version")
        let passed = version == .null ? GesValue.nothing : try RuntimeValues.decode(version)
        switch try answer.text("answer") {
        case "document":
            try call.setDocument(answer.text("text"), version: passed)
        case "record":
            guard let record = try GesValue(strictLiteral: answer.text("text")) else { throw ConformanceExecutionError.invalidInput("The record answer is no data literal.") }
            try call.setState(record, version: passed)
        case "model":
            guard let record = try GesValue(strictLiteral: answer.text("text")), let name = record.customTypeName else {
                throw ConformanceExecutionError.invalidInput("The model answer is no Record literal.")
            }
            ScriptedModel.schema = (name, (try? schemas.schema(name).hash) ?? 0)
            try call.setState(ScriptedModel(gesValue: record), version: passed)
        case "missing":
            try call.setMissing()
        case "notVisible":
            try call.setNotVisible()
        case "unchanged":
            try call.setUnchanged()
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

    func watchesChanged(_ host: GameEventScriptHost) throws { try answers.watchesChanged(host) }

    func handles(root: GesHandle?) throws -> [GesHandle]? { try answers.handles(root: root) }

    func enumerate(root: GesHandle?) throws -> GesHandleEnumeration? { try answers.enumerate(root: root) }

    func resolveRef(_ handle: GesHandle) throws -> GesValue { try answers.resolveRef(handle) }

    func resolve(_ call: GesHandleResolveCall) throws { try answers.resolve(call) }

    func commit(_ changes: [GesHandleChange]) throws {
        for change in changes { states.values[change.handle] = change.kind == .removed ? .nothing : change.state }
    }
}

// Records each commit of the host's own storage and its print; a call whose mode is fail throws after recording.
private final class RecordingWriter: GesCommitWriter {
    private let records: ScriptedRecords
    private let fails: [Bool]
    private var calls = 0

    init(_ records: ScriptedRecords, fails: [Bool]) {
        self.records = records
        self.fails = fails
    }

    func write(_ commit: GesStorageCommit) throws {
        records.printed = try commit.printStores()
        let kinds: [GesHandleChangeKind: String] = [.created: "created", .changed: "changed", .removed: "removed"]
        let changes: [[String: Any]] = try commit.changes.map { change in
            ["kind": kinds[change.kind]!, "entry": change.handle.description, "state": try RuntimeValues.encode(change.state), "revision": change.revision]
        }
        records.commits.append(["kind": Self.name(commit.kind), "id": commit.transactionId, "author": commit.author, "types": commit.types, "changes": changes])
        let fail = fails[min(calls, fails.count - 1)]
        calls += 1
        if fail { throw ScriptedResolverError(description: "The case's commit writer fails.") }
    }

    private static func name(_ kind: GesStorageCommitKind) -> String {
        switch kind {
        case .block: "block"
        case .changeRequest: "changeRequest"
        case .compensation: "compensation"
        case .load: "load"
        }
    }
}

// Records each call of the host's store listener; a failing one throws after recording.
private final class RecordingListener: GesStoreListener {
    private let records: ScriptedRecords
    private let fail: Bool

    init(_ records: ScriptedRecords, fail: Bool) {
        self.records = records
        self.fail = fail
    }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
        let texts = { (handles: [GesHandle]) in handles.map { String(describing: $0) } }
        records.storeChanges.append(["type": typeName, "created": texts(created), "changed": texts(changed), "removed": texts(removed)])
        if fail { throw ScriptedResolverError(description: "The case's store listener of @\(typeName) fails.") }
    }
}

// The change check's reader: the registered types and their resolvers; a cache resolver's authority owns nothing.
final class OwnedReader: GesChangeReader {
    var owned: [String: (type: GesHandleType, resolver: any GesHandleResolver)] = [:]

    func handleType(_ typeName: String) -> GesHandleType? { owned[typeName]?.type }

    func resolver(for type: GesHandleType) -> any GesHandleResolver { owned[type.name]!.resolver }
}
