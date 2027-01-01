// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The owner work the connections of one owning side share (specs/Network.md#push-work): an entry table per store and the
// scratch of a shared push round. A server end creates one and hands it to each connection; a lone connection owns its own.
final class GesNetworkOwnerShare {
    private var stores: [GesNetworkOwnerEntries?] = []

    // The scratch of the push rounds, reused from round to round.
    let round = GesNetworkPushRound()

    // The leases whose changes the share's connections push, and how deep those connections are in an operation that resolves or
    // writes entries: a lease that begins or ends meanwhile is pushed when the outermost one is done. The connections keep the
    // feeds, each of which keeps its share unowned.
    private struct Feed {
        weak var feed: GesNetworkLeaseFeed?
    }

    private var feeds: [Feed] = []
    var depth = 0

    func add(_ feed: GesNetworkLeaseFeed) { feeds.append(Feed(feed: feed)) }

    func remove(_ feed: GesNetworkLeaseFeed) { feeds.removeAll { $0.feed == nil || $0.feed === feed } }

    // The leases of a type whose changes the connections push, nil without any.
    func leases(_ typeName: String) -> GesLeases? {
        for feed in feeds {
            if let leases = feed.feed?.leases, leases.type.name == typeName { return leases }
        }
        return nil
    }

    func leave() {
        depth -= 1
        if depth > 0 || feeds.isEmpty { return }
        for feed in feeds { feed.feed?.flush() }
    }

    // The entry table of an owned store.
    func entries(_ store: GesNetworkStore, frameLimit: Int) -> GesNetworkOwnerEntries {
        while store.index >= stores.count { stores.append(nil) }
        if let entries = stores[store.index], entries.store === store { return entries }
        let entries = GesNetworkOwnerEntries(store, frameLimit: frameLimit)
        stores[store.index] = entries
        return entries
    }
}

// The owner entry table of one store: per entry the checked state of the latest answer, its encoding in the view, entry hash
// and native version, and the entries written from it, once per base the receivers hold. A table entry is reused while the
// resolver answers with the same answer object, so that checking, encoding, hashing and deltas run once per change for all
// connections; an encoding of an older answer lives on only as long as a connection holds it. Each entry counts the
// connections that hold its identity and leaves the table with the last of them; an entry no connection took leaves it when
// an index of its module no longer lists the identity or its resolver answers it missing. Each entry is a slot with a number
// that the connections' held maps use as key (specs/Network.md#push-work); the number of a slot that left the table is used
// again only once no push round runs, so that a round's slots never meet another identity's number.
final class GesNetworkOwnerEntries {
    let store: GesNetworkStore
    private var states: [GesNetworkStoreLink.Key: GesNetworkOwnerSlot] = [:]
    private var free: [Int] = []
    private var freed: [Int] = []
    private var next = 0
    private var rounds = 0
    private let sha256 = GesSha256()
    private let entry = GesWireBuffer()
    private let scratchLength: Int
    private var deltaScratch: [UInt8]

    init(_ store: GesNetworkStore, frameLimit: Int) {
        self.store = store
        scratchLength = min(store.boundView.maxByteCount, frameLimit)
        deltaScratch = [UInt8](repeating: 0, count: scratchLength)
    }

    // The number of identities the table keeps an entry for.
    var count: Int { states.count }

    // The slot of an identity, nil when the table keeps no entry for it.
    func find(_ id: GesNetworkStoreLink.Key) -> GesNetworkOwnerSlot? { states[id] }

    // The slot of an identity, made without holders when the table keeps no entry for it.
    func take(_ id: GesNetworkStoreLink.Key, _ identity: GesHandle) -> GesNetworkOwnerSlot {
        if let slot = states[id] { return slot }
        let slot = GesNetworkOwnerSlot(id, identity, free.popLast() ?? number())
        states[id] = slot
        return slot
    }

    private func number() -> Int {
        next += 1
        return next - 1
    }

    // Counts a connection that now holds the identity of a slot in the table.
    static func hold(_ slot: GesNetworkOwnerSlot) { slot.holders += 1 }

    // Counts a connection that no longer holds the identity; the last one takes the entry out of the table.
    func release(_ slot: GesNetworkOwnerSlot) {
        slot.holders -= 1
        if slot.holders <= 0 { drop(slot) }
    }

    // Holds back the numbers of slots that leave the table while a push round runs; rounds may nest.
    func beginRound() { rounds += 1 }

    func endRound() {
        rounds -= 1
        if rounds > 0 { return }
        free.append(contentsOf: freed)
        freed.removeAll(keepingCapacity: true)
    }

    private func drop(_ slot: GesNetworkOwnerSlot) {
        if slot.removed { return }
        states.removeValue(forKey: slot.id)
        slot.removed = true
        slot.owned = nil
        if rounds > 0 { freed.append(slot.number) } else { free.append(slot.number) }
    }

    // Drops the entries no connection holds in a module whose resolver's listing, the identities listed, no longer names
    // them: the objects were removed without an answer reporting them missing.
    func prune(_ module: String, _ listed: Set<GesNetworkStoreLink.Key>) {
        let pruned = states.values.filter { $0.holders == 0 && GesNetworkStoreLink.inModule($0.id.text, module) && !listed.contains($0.id) }
        for slot in pruned { drop(slot) }
    }

    // Checks the answer of a call; an answer of the same answer object, passed version and checks as the table's entry takes
    // that entry's checked state. Answers without a state are checked each time and leave no entry. With several views of the type
    // the call asks for the full state, whose check `full` shares between their tables, and each table keeps its own view of it,
    // also for an object outside a filtered view, so that the view's `where` runs once per answered state.
    func check(
        _ call: GesHandleResolveCall,
        _ id: GesNetworkStoreLink.Key,
        modelChecks: Bool,
        _ full: inout GesHandleState?
    ) throws -> (state: GesHandleState, owned: GesNetworkOwnedState?) {
        let answer = call.answer
        let object = call.answerObject
        let text = call.answerText
        let slot = states[id]
        if object == nil && text == nil {
            if answer == .missing, let slot {
                if slot.holders == 0 { drop(slot) } else { slot.owned = nil }
            }
            let state = try viewed(call, modelChecks, &full)
            // A state without an answer object to recognize it by gets an entry of its own, outside the table.
            if state.state.isNothing { return (state, nil) }
            return (state, GesNetworkOwnedState(call.handle, answer, nil, nil, call.passedVersion, modelChecks, state))
        }

        if let known = slot?.owned, known.matches(answer, object, text, call.passedVersion, modelChecks) { return (known.state, known) }
        let state = try viewed(call, modelChecks, &full)
        if state.state.isNothing && state.full.isNothing { return (state, nil) }
        let owned = GesNetworkOwnedState(call.handle, answer, object, text, call.passedVersion, modelChecks, state)
        (slot ?? take(id, call.handle)).owned = owned
        return (state, owned)
    }

    // The checked answer of a call in the store's view.
    private func viewed(_ call: GesHandleResolveCall, _ modelChecks: Bool, _ full: inout GesHandleState?) throws -> GesHandleState {
        let checked = try full ?? GesHandleStates.check(store.type, call, modelChecks: modelChecks)
        full = checked
        guard let projection = store.projection, call.projection == nil else { return checked }
        return try GesHandleStates.through(store.type, call.handle, projection, checked)
    }

    // Encodes an entry's state in the store's view and hashes it (specs/Schemas.md#entry-deltas), once per table entry.
    @discardableResult
    func encode(_ owned: GesNetworkOwnedState) throws -> GesNetworkEncoding {
        if let known = owned.encoding { return known }
        let bytes = try GesSchemaValues.encode(store.boundView, owned.state.state, bufferSize: scratchLength)
        let encoding = GesNetworkEncoding(GesEntryDelta.entryHash(sha256, bytes), bytes)
        owned.encoding = encoding
        return encoding
    }

    // The entry record of a state against the encoding a receiver holds, or in full without one; written once per base.
    func written(_ owned: GesNetworkOwnedState, _ base: GesNetworkEncoding?) throws -> [UInt8] {
        let encoding = try encode(owned)
        if let known = owned.find(base?.hash) { return known }
        if owned.native == nil {
            // A store that hides its versions writes none (specs/Network.md#reading-handles).
            owned.native = store.hidesVersion ? .nothing : try GesEntryDelta.nativeVersion(store.type, store.boundView, store.view, owned.state.version, encoding.bytes)
        }
        let item = GesEntryItem(owned.identity, encoding.hash, owned.native!, encoding.bytes)
        entry.clear()
        try GesEntryDelta.writeEntry(entry, store.boundView, item, base?.bytes, &deltaScratch)
        let bytes = Array(entry.bytes[0..<entry.length])
        owned.keep(base?.hash, bytes)
        return bytes
    }
}

// The entry of one identity in an owner entry table: its id and identity, the number the held maps know it by, the state of
// its latest kept answer, if any, and the number of connections that hold it. Removed once it left the table.
final class GesNetworkOwnerSlot {
    let id: GesNetworkStoreLink.Key
    let identity: GesHandle
    let number: Int
    var owned: GesNetworkOwnedState?
    var holders = 0
    var removed = false

    init(_ id: GesNetworkStoreLink.Key, _ identity: GesHandle, _ number: Int) {
        self.id = id
        self.identity = identity
        self.number = number
    }
}

// The encoding of an entry's state in the store's view and its entry hash, shared by the owner entry table and every
// connection that holds the state.
final class GesNetworkEncoding {
    let hash: GesHash32
    let bytes: [UInt8]

    init(_ hash: GesHash32, _ bytes: [UInt8]) {
        self.hash = hash
        self.bytes = bytes
    }
}

// What a connection holds of one entry: the slot of its identity, the encoding it holds and the version the resolver answered
// for it, which the next resolve of the entry passes as the held version. Updated in place.
final class GesNetworkHeld {
    let slot: GesNetworkOwnerSlot
    var encoding: GesNetworkEncoding
    var answer: GesValue

    init(_ slot: GesNetworkOwnerSlot, _ encoding: GesNetworkEncoding, _ answer: GesValue) {
        self.slot = slot
        self.encoding = encoding
        self.answer = answer
    }
}

// One entry of an owner entry table: the checked state of an answer, and once needed its encoding, entry hash, native version
// and the entry records written against the bases receivers held.
final class GesNetworkOwnedState {
    // The bases whose entry records a state keeps besides the first; the receivers of a push usually hold one.
    private static let moreBases = 3

    let identity: GesHandle
    let state: GesHandleState
    private let kind: GesHandleResolveCall.AnswerKind
    private let object: AnyObject?
    private let text: String?
    private let passed: GesValue
    private let modelChecks: Bool

    // The encoding of the state in the store's view and its entry hash; nil until encoded.
    var encoding: GesNetworkEncoding?
    var native: GesValue?

    // The first entry record written with its base, nil for a receiver without one, and the later ones, kept once a second
    // base is written; bases and records in parallel arrays, so that finding one copies no tuple.
    private var firstBase: GesHash32?
    private var firstRecord: [UInt8]?
    private var laterBases: [GesHash32?] = []
    private var laterRecords: [[UInt8]] = []
    private var nextMore = 0

    init(
        _ identity: GesHandle,
        _ kind: GesHandleResolveCall.AnswerKind,
        _ object: AnyObject?,
        _ text: String?,
        _ passed: GesValue,
        _ modelChecks: Bool,
        _ state: GesHandleState
    ) {
        self.identity = identity
        self.kind = kind
        self.object = object
        self.text = text
        self.passed = passed
        self.modelChecks = modelChecks
        self.state = state
    }

    // Whether an answer is the one this entry was checked from.
    func matches(_ answer: GesHandleResolveCall.AnswerKind, _ answerObject: AnyObject?, _ answerText: String?, _ version: GesValue, _ checks: Bool) -> Bool {
        guard answer == kind, checks == modelChecks, GesHandleStates.versionEquals(version, passed) else { return false }
        if let object { return answerObject === object }
        guard let text, let answerText else { return false }
        return text.utf8.elementsEqual(answerText.utf8)
    }

    func find(_ base: GesHash32?) -> [UInt8]? {
        if firstRecord != nil, firstBase == base { return firstRecord }
        for index in 0..<laterBases.count where laterBases[index] == base { return laterRecords[index] }
        return nil
    }

    func keep(_ base: GesHash32?, _ bytes: [UInt8]) {
        if firstRecord == nil {
            firstBase = base
            firstRecord = bytes
        } else if laterBases.count < Self.moreBases {
            laterBases.append(base)
            laterRecords.append(bytes)
        } else {
            laterBases[nextMore] = base
            laterRecords[nextMore] = bytes
            nextMore = (nextMore + 1) % Self.moreBases
        }
    }
}
