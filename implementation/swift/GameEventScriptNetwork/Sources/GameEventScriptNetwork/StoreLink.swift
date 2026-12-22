// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// The state of one store on one connection (specs/Network.md#stores): at the owner the resolver and the version of each entry the
// receiver holds, at the receiver the cache with its pending fetches and requests.
final class GesNetworkStoreLink {
    // The store frame kinds (specs/Network.md#store-frames).
    static let indexRequest: UInt8 = 0
    static let indexAnswer: UInt8 = 1
    static let resolveRequest: UInt8 = 2
    static let entries: UInt8 = 3
    static let forget: UInt8 = 4
    static let changeRequest: UInt8 = 5
    static let changeAnswer: UInt8 = 6
    static let compensate: UInt8 = 7
    static let compensationAnswer: UInt8 = 8
    static let subscribe: UInt8 = 9
    static let unsubscribe: UInt8 = 10
    static let subscriptionAnswer: UInt8 = 11
    static let pushed: UInt8 = 12

    // The target kinds of a subscribe frame.
    static let storeTarget: UInt8 = 0
    static let rootTarget: UInt8 = 1
    static let entryTarget: UInt8 = 2

    // The longest module name of an index request, in UTF-8 bytes.
    static let maxModuleBytes = 256

    // The room a frame header takes besides a module name: the kind, the final flag and the count.
    static let headerBytes = 1 + 1 + 10

    // An entry id compared and hashed by its exact scalars over UTF-8, as the C# port's ordinal comparer compares it.
    typealias Key = GesStore.IdKey

    let store: GesNetworkStore

    var type: GesHandleType { store.type }

    // The stores of the type, one per view the network lists, in store order; all have the same owner.
    let views: [GesNetworkStore]

    // Whether the network lists several views of the type: each is a store of its own, while one resolver answers the full state
    // for all of them (specs/Network.md#push-work).
    let several: Bool

    // Whether this side owns the objects and answers the other side's requests.
    let owner: Bool

    // The largest store frame either side sends.
    let frameLimit: Int

    // The projection the store's entries show; nil for the full state.
    let projection: GesSchema?

    // The projection the owner's resolver is asked for: the store's with one view, none with several.
    let asked: GesSchema?

    // Owner: the resolver of the type and the party it answers for; nil until own.
    var binding: GesHandleBinding?
    // Plain values check no exclusivity at run time, as in GesNetworkConnection.
    @exclusivity(unchecked) var party = 0

    // Owner: the leases that are the source of a lease type's store; nil for every other store.
    var leases: GesNetworkLeaseSession?

    // Owner: the first view of the leased type for a lease type's store, whose entries the other side sees only with the entry
    // they stand for; nil for every other store.
    var leaseRoot: GesNetworkStoreLink?

    // Owner: what the receiver holds of each entry, by the number of the entry's slot in the owner entry table
    // (GesNetworkOwnerEntries): the encoding, shared with every connection that holds the same state, and the version the
    // resolver answered for it, which the next resolve of the entry passes as the held version.
    var held = HeldMap()

    // Owner: what the receiver holds of the entry of a slot, nil when it holds none.
    func heldOf(_ slot: GesNetworkOwnerSlot?) -> GesNetworkHeld? {
        guard let slot, let held = held[slot.number], held.slot === slot else { return nil }
        return held
    }

    // Owner: the host that counts the subscribed targets as watches of its store; nil when own named none.
    weak var host: GameEventScriptHost?

    // Owner: the accepted subscriptions of the receiver by their number, with the encoded bytes of their initial state.
    private(set) var subscribers: [UInt64: (target: GesSubscriptionTarget, bytes: Int64)] = [:]

    // Owner: the coverage of the subscriptions, which a push round tests each changed entry against: whether one covers the whole
    // store, else the targets of all of them. Kept up to date as subscriptions start and end without walking all of them: a
    // count of the store-wide ones, and the other targets, which an end marks stale and the next push round rebuilds once, unless
    // the ended target was the last one added.
    private var coveredTargets: [GesSubscriptionTarget] = []
    @exclusivity(unchecked) private var storeSubscribers = 0
    private var targetsStale = false

    var coversStore: Bool { storeSubscribers > 0 }

    var targets: [GesSubscriptionTarget] {
        if targetsStale {
            coveredTargets.removeAll(keepingCapacity: true)
            for subscriber in subscribers.values where subscriber.target.kind != .store { coveredTargets.append(subscriber.target) }
            targetsStale = false
        }
        return coveredTargets
    }

    // Owner: starts, ends or ends all subscriptions of the receiver.
    func addSubscriber(_ number: UInt64, _ target: GesSubscriptionTarget, _ bytes: Int64) {
        if let replaced = subscribers.updateValue((target, bytes), forKey: number) { uncover(replaced.target) }
        if target.kind == .store {
            storeSubscribers += 1
        } else if !targetsStale {
            coveredTargets.append(target)
        }
    }

    @discardableResult
    func removeSubscriber(_ number: UInt64) -> (target: GesSubscriptionTarget, bytes: Int64)? {
        guard let removed = subscribers.removeValue(forKey: number) else { return nil }
        uncover(removed.target)
        return removed
    }

    func clearSubscribers() {
        subscribers.removeAll()
        coveredTargets.removeAll(keepingCapacity: true)
        storeSubscribers = 0
        targetsStale = false
    }

    private func uncover(_ target: GesSubscriptionTarget) {
        if target.kind == .store {
            storeSubscribers -= 1
        } else if !targetsStale, coveredTargets.last == target {
            coveredTargets.removeLast()
        } else {
            targetsStale = true
        }
    }

    // Owner: whether the static subscription of the store waits for own to name a resolver.
    var staticPending = false

    // Owner: the receiver's subscriptions that arrived before own named a resolver, in arrival order; own serves them.
    var pending: [(number: UInt64, target: GesSubscriptionTarget)] = []

    // Owner: the highest subscription number the receiver used; each subscribe frame names a higher one.
    var lastNumber: UInt64 = 0

    // Receiver: the subscriptions sent to the owner by number, accepted or still unanswered.
    var subscriptions: [UInt64: (target: GesSubscriptionTarget, accepted: Bool)] = [:]

    // Receiver: the pages of a pushed frame received so far, and their bytes.
    var pushedPages: [[UInt8]] = []
    var pushedBytes: Int64 = 0

    // Owner: requests that wait for room in the send queue, in arrival order.
    var deferred: [[UInt8]] = []
    @exclusivity(unchecked) var deferredHead = 0

    // Receiver: the cache, replaced by a new store on each change.
    var cache: GesStore

    // Receiver: the modules of the index requests not yet answered completely, in request order.
    var fetches: [String] = []
    var fetchHead = 0

    // Receiver: the items of the index answer being received.
    var indexItems: [GesEntryItem] = []

    // Receiver: the ids of the entries requested and not yet answered.
    var requested: Set<Key> = []

    // Receiver: the identities a held message waits for whose resolve request found no room in the send queue; they are
    // requested once it has room.
    var unsent: [GesHandle] = []
    var unsentIds: Set<Key> = []

    // Receiver: the bytes of the index answer pages received so far.
    var indexBytes: Int64 = 0

    // The identities collected for one request or one sent value, without repeats.
    var misses: [GesHandle] = []
    var missIds: Set<Key> = []

    // Receiver: the encoded bytes the cache holds.
    var bytes: Int64 = 0

    // Receiver: the resolver programs read the cache through.
    var resolver: (any GesHandleResolver)?

    // Receiver: the ids a held message waits for, answered pending until a repeated ask reads them; never evicted.
    var awaited: Set<Key> = []

    // Receiver: the waiters to notify once a requested entry arrives.
    var waiters: [any GesHandleWaiter] = []

    // Receiver: the use stamp of each cached entry, the last read or receipt; the lowest is evicted first.
    var uses: [Key: Int64] = [:]

    // Receiver: the ids evicted and forgotten towards the owner until a full entry or a marker answers them again.
    var forgotten: Set<Key> = []

    // The largest encoding of the view an entry may have, at most a frame, and a buffer of that length for deltas.
    var scratchLength: Int { min(store.boundView.maxByteCount, frameLimit) }
    lazy var deltaScratch = [UInt8](repeating: 0, count: scratchLength)

    init(_ store: GesNetworkStore, views: [GesNetworkStore], owner: Bool, frameLimit: Int64) {
        self.store = store
        self.views = views
        several = views.count > 1
        self.owner = owner
        self.frameLimit = Int(frameLimit)
        projection = store.view.name == store.type.stateName ? nil : store.view
        asked = several ? nil : projection
        cache = GesStore.cache(store.type, view: store.view)
    }

    // An empty cache of the store's view.
    func emptyCache() -> GesStore { GesStore.cache(store.type, view: store.view) }

    // Whether a deferred request waits.
    var hasDeferred: Bool { deferredHead < deferred.count }

    // Takes the oldest deferred request.
    func takeDeferred() -> [UInt8] {
        let message = deferred[deferredHead]
        deferredHead += 1
        if deferredHead == deferred.count {
            deferred.removeAll(keepingCapacity: true)
            deferredHead = 0
        }
        return message
    }

    // The module of the oldest unanswered fetch, or nil.
    var firstFetch: String? { fetchHead < fetches.count ? fetches[fetchHead] : nil }

    // Removes the oldest unanswered fetch.
    func completeFetch() {
        fetchHead += 1
        if fetchHead == fetches.count {
            fetches.removeAll(keepingCapacity: true)
            fetchHead = 0
        }
    }

    // The largest store frame of a network: room for its largest entry and a header, at least 64 KiB; 0 without stores.
    static func frameLimit(of network: GesBoundNetwork) -> Int64 {
        if network.stores.isEmpty { return 0 }
        var limit: Int64 = 65536
        for store in network.stores {
            let id = GesEntryDelta.idForm(store.type)
            let longest = max(id.isText ? id.maxLength : 0, store.type.part.map { $0.isText ? $0.maxLength : 0 } ?? 0)
            let key = 1 + max(10, 5 + min(longest, GesNetworkOptions.maximumBytes))
            // An identity of two keys, the form, the content hash, a native version and the payload with its length.
            let entry = 2 * key + 1 + 32 + 34 + 10 + min(Int64(store.boundView.maxByteCount), GesNetworkOptions.maximumBytes)
            limit = max(limit, entry + 512)
        }
        return min(limit, GesNetworkOptions.maximumBytes)
    }

    // Whether a subscription target covers an entry: a store target every entry, a root target the parts with its id, an
    // entry target its own entry.
    static func covers(_ target: GesSubscriptionTarget, _ identity: GesHandle) -> Bool {
        switch target.kind {
        case .store: true
        case .root: GesHandle.keyEquals(target.handle!.id, identity.id)
        case .entry: target.handle! == identity
        }
    }

    // Whether an entry id lies in a module: every id for the empty module name.
    static func inModule(_ id: String, _ module: String) -> Bool {
        if module.isEmpty { return true }
        let bytes = id.utf8
        let prefix = module.utf8
        if bytes.count <= prefix.count || !bytes.starts(with: prefix) { return false }
        return bytes[bytes.index(bytes.startIndex, offsetBy: prefix.count)] == 0x2E
    }
}
