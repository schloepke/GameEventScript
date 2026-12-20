// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// Reconnecting (specs/Network.md#reconnecting): a client of a client end with a reconnect policy keeps its connection when
// the session's transport ends. It suspends, keeps what it queued and cached, and greets the server again over the next
// transport the end opens; the welcome starts a new session, which drops what the previous one queued and empties the
// caches.
extension GesNetworkConnection {
    // Connected or suspended: sends, publishes and store requests queue within the connected limits.
    var live: Bool { state == .connected || state == .suspended }

    // A client greets the server: the first time and again after each attached transport while suspended.
    var awaitsWelcome: Bool { state == .hello || state == .suspended }

    // Whether a drop with the code suspends instead of closing: only a session that reached connected reconnects, and only
    // after the transport ended, the peer stayed silent or the server restarts. A server with a resume window keeps the
    // session of a client that holds its key after the transport ended or the client stayed silent
    // (specs/Network.md#resuming).
    func suspends(_ code: String) -> Bool {
        if state != .connected && state != .suspended { return false }
        if isClient {
            return reconnects && (code == GesNetworkCodes.transportClosed || code == GesNetworkCodes.timeout || code == GesNetworkCodes.restarting)
        }
        return resumeWindow > 0 && resumeKey != nil && (code == GesNetworkCodes.transportClosed || code == GesNetworkCodes.timeout)
    }

    // Sets the token of the next hello.
    func setToken(_ token: [UInt8]) throws {
        if token.count > GesNetworkWire.maximumTokenBytes { throw GesApiError.invalidArgument("A token holds at most 512 bytes.") }
        self.token = token
    }

    // Suspends after a drop: the transport and its handshake state are gone; queues, numbering and caches stay until the
    // next welcome.
    func suspend(_ code: String, _ detail: String, _ byPeer: Bool) {
        ownState = .suspended
        detached = true
        carrier = nil
        dropCode = code
        dropDetail = detail
        dropByPeer = byPeer
        closePending = false
        helloSent = false
        welcomePending = false
        retryPending = false
        retryAccepted = false
        helloSealed = false
        ephemeralStale = true
        encrypted = false
        sealing = false
        keys = nil
        if !pinned { serverKey = nil }
        streamLength = 0
        sentCount = 0
        ackedIndex = -1
        receivedCount = 0
        ackDue = false
        roundTripMicroseconds = -1
        bulkWritten = 0
        resetDatagramTransport()
        suspendLeases()
    }

    // Attaches the next transport at the time: the connection greets the server again, and the timeout counts from now.
    func reattach(_ now: Int64) throws {
        try advance(now)
        lastReceive = self.now
        lastSend = self.now
        detached = false
    }

    // Gives up reconnecting: the connection closes with the code of the last drop, without a packet.
    func giveUp() {
        if state != .suspended { return }
        detached = false
        ownState = .closed
        dropSending()
        forgetParty()
        notifyStoreWaiters()
        endStoreSubscriptions()
        _ = addEvent(.closed, -1, UnsafeRawBufferPointer(start: nil, count: 0), .none, dropCode, dropDetail, dropByPeer)
        closeLeases()
    }

    // A welcome after a reconnect starts a new session: what the previous one queued is dropped, the numbering of every
    // message, transfer, topic state and tick restarts, and the owner forgets the other side's subscriptions. The token and
    // the party values stay.
    func resetSession() {
        dropSending()
        reliableBase = sendReliable.nextSerial
        transferBase = sendBulk.nextSerial
        for index in peerCancelled.indices { peerCancelled[index] = 0 }
        for case let slot? in sendLatest { slot.reset() }
        resetTicks()
        nextReliableId = 0
        nextBulkId = 0
        bulkIdsWrapped = false
        receiveReliable.reset(numbering: true)
        receiveBulk.reset(numbering: true)
        for case let assembly? in receiveLatest { assembly.reset(numbering: true) }
        resetDatagramSession()
        for case let topic? in topics { topic.reset() }
        receivedReliableCount = 0
        receivedTransferCount = 0
        unholdAll()
        for link in storeLinks {
            for subscriber in link.subscribers.values { releaseSubscriber(link, subscriber) }
            link.clearSubscribers()
            link.pending.removeAll()
            link.staticPending = false
            link.lastNumber = 0
            for position in link.deferredHead..<link.deferred.count { storeDeferredBytes -= Int64(link.deferred[position].count) }
            link.deferred.removeAll()
            link.deferredHead = 0
            link.fetches.removeAll()
            link.fetchHead = 0
            link.indexItems.removeAll()
            link.requested.removeAll()
            link.unsent.removeAll()
            link.unsentIds.removeAll()
            link.misses.removeAll()
            link.missIds.removeAll()
            link.forgotten.removeAll()
            link.pushedPages.removeAll()
            storeIndexBytes -= link.indexBytes + link.pushedBytes
            link.indexBytes = 0
            link.pushedBytes = 0
        }
        pendingSubscriberCount = 0
        recountPending()
    }

    // The pending received bytes are those of the events not yet taken.
    func recountPending() {
        pending = 0
        pendingBulk = 0
        for position in eventHead..<events.count {
            let entry = events[position]
            if entry.counter == .pending {
                pending += Int64(entry.length)
            } else if entry.counter == .bulk {
                pendingBulk += Int64(entry.length)
            }
        }
    }

    // After the connected event of a new session: every open change request is answered #unreachable, every cache is
    // emptied with reason reset, and the held messages ask again.
    func reportReset() {
        for open in openChanges {
            let unreachable = Int64(GesTransactionReason.unreachable.rawValue)
            if reserveEvent(.changeAnswered, open.store, 0, .none, "", "", false, 0, open.transaction, unreachable) == nil {
                _ = fail(GesNetworkCodes.queueFull)
                return
            }
        }
        openChanges.removeAll()
        var index = 0
        while index < storeLinks.count && state == .connected {
            let link = storeLinks[index]
            defer { index += 1 }
            if link.owner { continue }
            let entries = link.cache.entries
            storeBytes -= link.bytes
            link.bytes = 0
            link.uses.removeAll()
            if entries.isEmpty { continue }
            var removed = entries.map { GesStoreRemoval(handle: $0.handle.withView(.nothing, ""), reason: .reset) }
            removed.sort { GesEntryDelta.compare($0.handle, $1.handle) < 0 }
            link.cache = link.emptyCache()
            _ = addStoreUpdated(index, [], [], [], removed)
        }
        notifyStoreWaiters()
    }

    // After the static subscriptions of a new session: the receiver's other subscriptions are sent again under their
    // numbers, in ascending order, each waiting for its answer.
    func resubscribe() {
        var live: [(number: UInt64, index: Int, target: GesSubscriptionTarget)] = []
        for index in 0..<storeLinks.count where !storeLinks[index].owner {
            for (number, subscription) in storeLinks[index].subscriptions where number > 0 { live.append((number, index, subscription.target)) }
        }
        live.sort { $0.number < $1.number }
        for subscription in live {
            if state != .connected { return }
            storeLinks[subscription.index].subscriptions[subscription.number] = (subscription.target, false)
            if !writeSubscribe(subscription.index, subscription.number, subscription.target, strict: false) { _ = fail(GesNetworkCodes.queueFull) }
        }
    }
}
