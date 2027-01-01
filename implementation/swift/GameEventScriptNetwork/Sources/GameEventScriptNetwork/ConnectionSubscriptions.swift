// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Store subscriptions across a connection (specs/Network.md#store-subscriptions): the receiver asks the owner to keep a
// target of its cache current; the owner answers with the initial state and then pushes each change of a covered entry.
extension GesNetworkConnection {
    private typealias Link = GesNetworkStoreLink

    // The answers of a subscribe frame on the wire.
    private static let subscriptionAccepted: UInt8 = 0
    private static let subscriptionLimit: UInt8 = 1
    private static let subscriptionMissing: UInt8 = 2
    private static let subscriptionNotEnumerable: UInt8 = 3

    /// The listener an owner host registers with `withStoreListener` for each store this side owns: after each commit or
    /// report it pushes the changed entries the other side's store subscriptions cover as one pushed frame
    /// (specs/Network.md#store-subscriptions). A push that does not fit the send queue or a resolver that fails closes the
    /// connection as an answer does.
    public var storeListener: any GesStoreListener { changeEnd }

    // Both sides once connected: each store of a subscribes route is subscribed as a whole under the reserved number 0
    // (specs/Network.md#static-subscriptions). The owner serves it at once, or once own names the resolver; its initial state
    // thus precedes every message the owner sends afterwards. The receiver's host counts nothing.
    func startStaticSubscriptions() {
        var index = 0
        while index < storeLinks.count && state == .connected {
            let link = storeLinks[index]
            if link.store.subscribed {
                if !link.owner {
                    // The target names the view where the type alone does not.
                    let named = network.findStore(link.type.name) !== link.store
                    link.subscriptions[0] = (try! GesSubscriptionTarget.forStore(link.type.name, projection: named ? link.store.view.name : ""), false)
                } else if link.binding == nil {
                    link.staticPending = true
                } else {
                    serveStaticSubscription(index, link)
                }
            }
            index += 1
        }
    }

    func serveStaticSubscription(_ index: Int, _ link: GesNetworkStoreLink) {
        link.staticPending = false
        _ = serving(link) { try subscribe(index, link, 0, try GesSubscriptionTarget.forStore(link.type.name)) }
    }

    // Owner: once own names the resolver, serves the static subscription and then the waiting ones in arrival order.
    func serveWaitingSubscriptions(_ index: Int, _ link: GesNetworkStoreLink) {
        if !live { return }
        if link.staticPending { serveStaticSubscription(index, link) }
        if link.pending.isEmpty { return }
        let waiting = link.pending
        link.pending.removeAll()
        pendingSubscriberCount -= waiting.count
        for (number, target) in waiting {
            if !live || !serving(link, { try subscribe(index, link, number, target) }) { return }
        }
    }

    // Receiver: whether the static subscription of a view's store keeps it current, without a name that of the full state or
    // else of the only view: declared before the handshake, afterwards while the owner has not refused it and the connection lasts.
    func subscribesStore(_ typeName: String, _ projection: String) -> Bool {
        guard let store = findView(typeName, projection) else { return false }
        let link = storeLinks[store.index]
        if link.owner || !link.store.subscribed { return false }
        return state != .connected && state != .closed && state != .suspended || link.subscriptions[0] != nil
    }

    // Receiver: sends a subscribe frame for a target of a store this side receives. False when the owner cannot be asked. A view
    // the network does not list, or none named among several without the full state, and an attached type without a line in its root's
    // block are refused here, without a frame (specs/Network.md#choosing-a-view).
    func sendSubscribe(_ target: GesSubscriptionTarget) -> Bool {
        if !live { return false }
        guard let store = findView(target.typeName, target.projection) else {
            if let side = network.views(target.typeName).first?.side ?? network.unsharedSide(target.typeName), (side == .client) != isClient { _ = addSubscriptionRefused(-1, target, .notShared) }
            return false
        }
        let number = subscriptionNumber + 1
        if !takes(store.index, target) || !writeSubscribe(store.index, number, target, strict: true) { return false }
        subscriptionNumber = number
        storeLinks[store.index].subscriptions[number] = (target, false)
        return true
    }

    // Receiver: whether sendSubscribe would send its frame now, without sending it or reporting a refusal.
    func canSubscribe(_ target: GesSubscriptionTarget) -> Bool {
        guard live, let store = findView(target.typeName, target.projection), takes(store.index, target) else { return false }
        writeSubscribeFrame(subscriptionNumber + 1, target)
        return hasStoreRoom(storeFrame.length, true)
    }

    // Receiver: whether the owner of a store could take a target. A root needs a type with a part, an entry the part its type
    // has; the owner would close the connection otherwise.
    private func takes(_ index: Int, _ target: GesSubscriptionTarget) -> Bool {
        let link = storeLinks[index]
        if link.owner { return false }
        if let handle = target.handle, !link.type.takesId(handle) { return false }
        return switch target.kind {
        case .store: true
        case .root: link.type.part != nil
        default: target.handle!.hasPart == (link.type.part != nil)
        }
    }

    // Queues a subscribe frame; strict also applies the byte limit of the send queue.
    func writeSubscribe(_ index: Int, _ number: UInt64, _ target: GesSubscriptionTarget, strict: Bool) -> Bool {
        writeSubscribeFrame(number, target)
        if !hasStoreRoom(storeFrame.length, strict) { return false }
        enqueueStoreFrame(index)
        return true
    }

    private func writeSubscribeFrame(_ number: UInt64, _ target: GesSubscriptionTarget) {
        storeFrame.clear()
        storeFrame.writeByte(Link.subscribe)
        storeFrame.writeVarint(number)
        storeFrame.writeByte(target.kind == .store ? Link.storeTarget : target.kind == .root ? Link.rootTarget : Link.entryTarget)
        if let handle = target.handle { GesEntryDelta.writeIdentity(storeFrame, handle) }
    }

    // Receiver: ends a subscription and tells the owner, if it can still be told.
    func sendUnsubscribe(_ target: GesSubscriptionTarget) {
        guard let store = findView(target.typeName, target.projection) else { return }
        let link = storeLinks[store.index]
        guard let number = link.subscriptions.keys.sorted().first(where: { link.subscriptions[$0]!.target == target }) else { return }
        link.subscriptions.removeValue(forKey: number)
        if live && !writeUnsubscribe(store.index, number) { _ = fail(GesNetworkCodes.queueFull) }
    }

    private func writeUnsubscribe(_ index: Int, _ number: UInt64) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(Link.unsubscribe)
        storeFrame.writeVarint(number)
        if !hasStoreRoom(storeFrame.length, false) { return false }
        enqueueStoreFrame(index)
        return true
    }

    // Owner: reads a subscribe frame and answers it with the initial state and the answer frame.
    func serveSubscribe(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let number = try cursor.readVarint()
        if number <= link.lastNumber { return fail(GesNetworkCodes.malformed) }
        link.lastNumber = number
        let target: GesSubscriptionTarget?
        switch try cursor.readByte() {
        case Link.storeTarget: target = try? GesSubscriptionTarget.forStore(link.type.name)
        case Link.rootTarget: target = try? GesSubscriptionTarget.forHandle(try GesEntryDelta.readRoot(&cursor, link.type), root: true)
        case Link.entryTarget: target = try? GesSubscriptionTarget.forHandle(try GesEntryDelta.readIdentity(&cursor, link.type), root: false)
        default: target = nil
        }

        guard let target, cursor.atEnd else { return fail(GesNetworkCodes.malformed) }
        return serving(link) { try subscribe(index, link, number, target) }
    }

    private func subscribe(_ index: Int, _ link: GesNetworkStoreLink, _ number: UInt64, _ target: GesSubscriptionTarget) throws -> Bool {
        guard let binding = link.binding else {
            // Before own the subscription waits, as a static one does; the waiting ones count against the limit.
            if subscriberCount + pendingSubscriberCount >= maxSubscriptions { return writeSubscriptionAnswer(index, number, Self.subscriptionLimit) }
            link.pending.append((number, target))
            pendingSubscriberCount += 1
            return true
        }
        var identities: [GesHandle] = []
        if target.kind == .entry {
            identities.append(target.handle!)
        } else {
            guard let handles = try listHandles(binding) else { return writeSubscriptionAnswer(index, number, Self.subscriptionNotEnumerable) }
            for handle in handles {
                if handle.typeName != link.type.name { throw GesHandleStates.invalidHandles(link.type, "a handle of another type") }
                let identity = handle.withView(.nothing, "")
                if Link.covers(target, identity) { identities.append(identity) }
            }

            // What the receiver holds and the owner no longer lists is removed by the initial state.
            for holding in link.held.values where Link.covers(target, holding.slot.identity) { identities.append(holding.slot.identity) }
            identities = Self.sortedUnique(identities)
        }

        try resolveStates(link, binding, identities)
        if target.kind == .entry && link.leases == nil && !storeUnchanged[0] && storeStates[0].state.isNothing && !storeStates[0].notVisible {
            // A missing entry is refused, except for a lease, whose absence is an ordinary state that a later lease ends; one the
            // receiver holds is removed first. An entry that is not visible is accepted
            // with its notVisible marker as the initial state, as a subscription holds it when its entry leaves the view.
            if heldOf(link, .init(GesStore.entryId(identities[0]))) != nil, try !serveEntries(index, link, identities, false, Link.entries, resolved: true) { return false }
            return writeSubscriptionAnswer(index, number, Self.subscriptionMissing)
        }
        if target.kind != .entry {
            // The initial state lists the visible entries and markers only for what the receiver holds.
            var kept = 0
            for position in 0..<identities.count {
                if storeStates[position].state.isNothing && heldOf(link, .init(GesStore.entryId(identities[position]))) == nil { continue }
                identities[kept] = identities[position]
                storeStates[kept] = storeStates[position]
                storeUnchanged[kept] = storeUnchanged[position]
                storeOwned[kept] = storeOwned[position]
                kept += 1
            }

            identities.removeSubrange(kept...)
            storeStates.removeSubrange(kept...)
            storeUnchanged.removeSubrange(kept...)
            storeOwned.removeSubrange(kept...)
        }

        var bytes: Int64 = 0
        let entries = ownerEntries(link)
        for position in 0..<storeStates.count {
            // An entry answered unchanged is the one the receiver holds, with its encoding.
            if storeUnchanged[position] {
                bytes += Int64(heldOf(link, .init(GesStore.entryId(identities[position])))!.encoding.bytes.count)
            } else if let owned = storeOwned[position] {
                bytes += Int64(try entries.encode(owned).bytes.count)
            }
        }

        if subscriberCount + pendingSubscriberCount >= maxSubscriptions || subscribedBytes + bytes > maxSubscribedBytes { return writeSubscriptionAnswer(index, number, Self.subscriptionLimit) }
        guard try serveEntries(index, link, identities, false, Link.entries, resolved: true), writeSubscriptionAnswer(index, number, Self.subscriptionAccepted) else { return false }
        link.addSubscriber(number, target, bytes)
        subscriberCount += 1
        subscribedBytes += bytes
        link.host?.holdOwned(target)
        return true
    }

    static func sortedUnique(_ identities: [GesHandle]) -> [GesHandle] {
        var sorted = identities
        sorted.sort { GesEntryDelta.compare($0, $1) < 0 }
        var kept = 0
        for position in 0..<sorted.count where kept == 0 || GesEntryDelta.compare(sorted[kept - 1], sorted[position]) != 0 {
            sorted[kept] = sorted[position]
            kept += 1
        }
        sorted.removeSubrange(kept...)
        return sorted
    }

    private func writeSubscriptionAnswer(_ index: Int, _ number: UInt64, _ answer: UInt8) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(Link.subscriptionAnswer)
        storeFrame.writeVarint(number)
        storeFrame.writeByte(answer)
        return enqueueOwnerFrame(index)
    }

    // Owner: ends a subscription; a number without one, such as a refused subscription's, is ignored.
    func serveUnsubscribe(_ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let number = try cursor.readVarint()
        if !cursor.atEnd || number > link.lastNumber { return fail(GesNetworkCodes.malformed) }
        if let subscriber = link.removeSubscriber(number) {
            releaseSubscriber(link, subscriber)
        } else if let position = link.pending.firstIndex(where: { $0.number == number }) {
            link.pending.remove(at: position)
            pendingSubscriberCount -= 1
        }
        return true
    }

    func releaseSubscriber(_ link: GesNetworkStoreLink, _ subscriber: (target: GesSubscriptionTarget, bytes: Int64)) {
        subscriberCount -= 1
        subscribedBytes -= subscriber.bytes
        link.host?.releaseOwned(subscriber.target)
    }

    // Receiver: reads the owner's answer to a subscription; a refusal ends it and is reported.
    func receiveSubscriptionAnswer(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let number = try cursor.readVarint()
        let answer = try cursor.readByte()
        if !cursor.atEnd || answer > Self.subscriptionNotEnumerable || number == 0 && !link.store.subscribed || number > subscriptionNumber { return fail(GesNetworkCodes.malformed) }
        // An answer to a subscription this side ended already is ignored.
        guard let subscription = link.subscriptions[number] else { return true }
        // The owner answers each subscription once; a second answer to an accepted one is malformed.
        if subscription.accepted { return fail(GesNetworkCodes.malformed) }
        if answer == Self.subscriptionAccepted {
            link.subscriptions[number] = (subscription.target, true)
            // The initial state arrived before the answer; the receiving host takes its filtered watches' membership from it
            // once the embedding took the events before, so that their changes still fire against the membership they changed.
            if eventHead == events.count {
                receivingHost?.acceptSubscription(subscription.target)
                return true
            }
            // An accepted answer waits in the event queue as an event of kind none whose total holds the subscription number;
            // taking it reports it, unless the subscription ended in the meantime, and yields no event.
            return reserveEvent(.none, index, 0, .none, "", "", false, -1, 0, Int64(bitPattern: number), subscription: subscription.target) != nil || fail(GesNetworkCodes.queueFull)
        }

        link.subscriptions.removeValue(forKey: number)
        let refusal: GesSubscriptionRefusal = answer == Self.subscriptionLimit ? .limit : answer == Self.subscriptionMissing ? .missing : .notEnumerable
        return addSubscriptionRefused(index, subscription.target, refusal)
    }

    // Receiver: takes a waiting acceptance from the event queue and reports it when its subscription still lasts.
    func takeAcceptedSubscription(_ index: Int, _ number: UInt64, _ target: GesSubscriptionTarget) {
        if storeLinks[index].subscriptions[number]?.accepted == true { receivingHost?.acceptSubscription(target) }
    }

    // Receiver: a refusal ends the subscription in the receiving host itself; the event informs the embedding.
    private func addSubscriptionRefused(_ index: Int, _ target: GesSubscriptionTarget, _ refusal: GesSubscriptionRefusal) -> Bool {
        receivingHost?.refuseSubscription(target, reason: refusal)
        return reserveEvent(.subscriptionRefused, index, 0, .none, "", "", false, -1, 0, Self.refusalCode(refusal), subscription: target) != nil || fail(GesNetworkCodes.queueFull)
    }

    // The refusal of a subscriptionRefused event travels in its total, as the C# port's enum value.
    private static func refusalCode(_ refusal: GesSubscriptionRefusal) -> Int64 {
        switch refusal {
        case .limit: 0
        case .missing: 1
        case .notEnumerable: 2
        case .notShared: 3
        }
    }

    static func refusal(_ total: Int64) -> GesSubscriptionRefusal {
        switch total {
        case 1: .missing
        case 2: .notEnumerable
        case 3: .notShared
        default: .limit
        }
    }

    // Receiver: collects the pages of a pushed frame, counted against the cache bytes; the final one applies them as one state.
    func receivePushed(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws -> Bool {
        if message.count < 2 || message[1] > 1 { return fail(GesNetworkCodes.malformed) }
        link.pushedPages.append(message)
        link.pushedBytes += Int64(message.count)
        storeIndexBytes += Int64(message.count)
        if storeBytes + storeIndexBytes > maxStoreBytes && !fitPendingStoreBytes() { return false }
        if message[1] == 0 { return true }

        let pages = link.pushedPages
        link.pushedPages.removeAll()
        storeIndexBytes -= link.pushedBytes
        link.pushedBytes = 0
        let received = ReceivedEntries()
        link.misses.removeAll(keepingCapacity: true)
        link.missIds.removeAll(keepingCapacity: true)
        for page in pages where try !readEntries(link, page, 2, received) { return false }
        return applyEntries(index, link, received, true)
    }

    // Receiver: whether a subscription covers an entry; accepted only counts the ones the owner accepted.
    static func subscribed(_ link: GesNetworkStoreLink, _ identity: GesHandle, _ accepted: Bool) -> Bool {
        link.subscriptions.values.contains { ($0.accepted || !accepted) && Link.covers($0.target, identity) }
    }

    // Receiver: whether a subscription the owner has not answered yet covers an entry, whose initial state it may be.
    static func unanswered(_ link: GesNetworkStoreLink, _ identity: GesHandle) -> Bool {
        !link.subscriptions.isEmpty && link.subscriptions.values.contains { !$0.accepted && Link.covers($0.target, identity) }
    }

    // Receiver: when the cache cannot free enough bytes, refuses the newest subscription with limit, which makes the entries
    // it alone covered evictable. False when there is none left to refuse or the connection closed.
    func refuseNewestSubscription() -> Bool {
        var newest: UInt64 = 0
        var found = -1
        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            if link.owner { continue }
            // Numbers above 0 rise across the stores; the static subscriptions share 0, the later store's counts as newer.
            for number in link.subscriptions.keys where found < 0 || number >= newest {
                newest = number
                found = index
            }
        }

        if found < 0 { return false }
        let target = storeLinks[found].subscriptions.removeValue(forKey: newest)!.target
        if !writeUnsubscribe(found, newest) { return fail(GesNetworkCodes.queueFull) }
        return addSubscriptionRefused(found, target, .limit)
    }

    // A closed connection ends every subscription: the owner releases what its host counts and the entries the receiver held
    // in the owner entry tables, the receiver forgets them.
    func endStoreSubscriptions() {
        endSubscribers()
        for link in storeLinks {
            link.subscriptions.removeAll()
            link.pushedPages.removeAll()
            storeIndexBytes -= link.pushedBytes
            link.pushedBytes = 0
        }
    }

    // Owner: ends the other side's subscriptions and forgets what it holds.
    func endSubscribers() {
        unholdAll()
        for link in storeLinks {
            for number in link.subscribers.keys.sorted() { releaseSubscriber(link, link.subscribers[number]!) }
            link.clearSubscribers()
            link.pending.removeAll()
        }
        pendingSubscriberCount = 0
    }

    // Owner: the end of the connection is released, so nobody drives it any more: what it counts elsewhere for the other side
    // ends, its subscriptions at this side's hosts and its leases. Nothing is left to end for a connection that closed.
    func releaseOwner() {
        endSubscribers()
        closeLeases()
    }
}
