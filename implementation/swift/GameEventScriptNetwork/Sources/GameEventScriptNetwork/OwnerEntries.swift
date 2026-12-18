// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// The owner work the connections of one owning side share (specs/Network.md#push-work): an entry table per store and the
// scratch of a shared push round. A server end creates one and hands it to each connection; a lone connection owns its own.
final class GesNetworkOwnerShare {
    private var stores: [GesNetworkOwnerEntries?] = []

    // The scratch of the push rounds, reused from round to round.
    let round = GesNetworkPushRound()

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
// an index of its module no longer lists the identity or its resolver answers it missing.
final class GesNetworkOwnerEntries {
    // The entry of one identity: the state of its latest kept answer, if any, and the number of connections that hold it.
    private final class Slot {
        var owned: GesNetworkOwnedState?
        var holders = 0
    }

    let store: GesNetworkStore
    private var states: [GesNetworkStoreLink.Key: Slot] = [:]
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

    // Counts a connection that now holds the identity.
    func hold(_ id: GesNetworkStoreLink.Key) {
        if let slot = states[id] {
            slot.holders += 1
        } else {
            let slot = Slot()
            slot.holders = 1
            states[id] = slot
        }
    }

    // Counts a connection that no longer holds the identity; the last one takes the entry out of the table.
    func release(_ id: GesNetworkStoreLink.Key) {
        guard let slot = states[id] else { return }
        slot.holders -= 1
        if slot.holders <= 0 { states.removeValue(forKey: id) }
    }

    // Drops the entries no connection holds in a module whose resolver's listing, the identities listed, no longer names
    // them: the objects were removed without an answer reporting them missing.
    func prune(_ module: String, _ listed: Set<GesNetworkStoreLink.Key>) {
        let pruned = states.filter { $0.value.holders == 0 && GesNetworkStoreLink.inModule($0.key.text, module) && !listed.contains($0.key) }.keys
        for id in pruned { states.removeValue(forKey: id) }
    }

    // Checks the answer of a call; an answer of the same answer object, passed version and checks as the table's entry takes
    // that entry's checked state. Answers without a state are checked each time and leave no entry.
    func check(_ call: GesHandleResolveCall, _ id: GesNetworkStoreLink.Key, modelChecks: Bool) throws -> (state: GesHandleState, owned: GesNetworkOwnedState?) {
        let answer = call.answer
        let object = call.answerObject
        let text = call.answerText
        let slot = states[id]
        if object == nil && text == nil {
            if answer == .missing, let slot {
                if slot.holders == 0 { states.removeValue(forKey: id) } else { slot.owned = nil }
            }
            let state = try GesHandleStates.check(store.type, call, modelChecks: modelChecks)
            // A state without an answer object to recognize it by gets an entry of its own, outside the table.
            if state.state.isNothing { return (state, nil) }
            return (state, GesNetworkOwnedState(call.handle, answer, nil, nil, call.passedVersion, modelChecks, state))
        }

        if let known = slot?.owned, known.matches(answer, object, text, call.passedVersion, modelChecks) { return (known.state, known) }
        let state = try GesHandleStates.check(store.type, call, modelChecks: modelChecks)
        if state.state.isNothing { return (state, nil) }
        let owned = GesNetworkOwnedState(call.handle, answer, object, text, call.passedVersion, modelChecks, state)
        if let slot {
            slot.owned = owned
        } else {
            let slot = Slot()
            slot.owned = owned
            states[id] = slot
        }
        return (state, owned)
    }

    // Encodes an entry's state in the store's view and hashes it (specs/Schemas.md#entry-deltas), once per table entry.
    @discardableResult
    func encode(_ owned: GesNetworkOwnedState) throws -> GesNetworkOwnedState {
        if owned.encoded != nil { return owned }
        let encoded = try GesSchemaValues.encode(store.boundView, owned.state.state, bufferSize: scratchLength)
        owned.hash = GesEntryDelta.entryHash(sha256, encoded)
        owned.encoded = encoded
        return owned
    }

    // The entry record of a state against the encoding a receiver holds, or in full without one; written once per base.
    func written(_ owned: GesNetworkOwnedState, _ base: (hash: GesHash32, encoded: [UInt8])?) throws -> [UInt8] {
        try encode(owned)
        if let known = owned.find(base?.hash) { return known }
        if owned.native == nil {
            owned.native = try GesEntryDelta.nativeVersion(store.type, store.boundView, store.view, owned.state.version, owned.encoded!)
        }
        let item = GesEntryItem(owned.identity, owned.hash!, owned.native!, owned.encoded!)
        entry.clear()
        try GesEntryDelta.writeEntry(entry, store.boundView, item, base?.encoded, &deltaScratch)
        let bytes = Array(entry.bytes[0..<entry.length])
        owned.keep(base?.hash, bytes)
        return bytes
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

    var encoded: [UInt8]?
    var hash: GesHash32?
    var native: GesValue?

    // The first entry record written, and the later ones, kept once a second base is written.
    private var first: (base: GesHash32?, bytes: [UInt8])?
    private var more: [(base: GesHash32?, bytes: [UInt8])] = []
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
        if let first, first.base == base { return first.bytes }
        for written in more where written.base == base { return written.bytes }
        return nil
    }

    func keep(_ base: GesHash32?, _ bytes: [UInt8]) {
        if first == nil {
            first = (base, bytes)
        } else if more.count < Self.moreBases {
            more.append((base, bytes))
        } else {
            more[nextMore] = (base, bytes)
            nextMore = (nextMore + 1) % Self.moreBases
        }
    }
}
