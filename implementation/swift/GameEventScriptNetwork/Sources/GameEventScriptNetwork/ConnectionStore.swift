// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The stores of a connection (specs/Network.md#stores): the owner answers index and resolve requests with entries and
// sends the entries a sent value names; the receiver keeps the cache a program reads through its resolver.
extension GesNetworkConnection {
    private typealias Link = GesNetworkStoreLink

    private static let networkOrigin = GesSourceLocation(sourceName: "network")

    /// Registers the resolver that answers the other side's index and resolve requests for a store this side owns, and
    /// whose states a value sent on a route with `sending state` carries. One call serves every view the network lists of the
    /// type; with several, each resolve call asks for the full state, which the connection filters and projects for each view
    /// (specs/Network.md#push-work). A later call replaces the resolver.
    /// - Parameters:
    ///   - type: The handle type of a store this side owns.
    ///   - resolver: The resolver; its `GesHandleResolver.handles(root:)` lists the store's objects.
    ///   - party: The party passed to every resolve call.
    ///   - host: The host that keeps the store, or nil. The other side's accepted store subscriptions count as owned
    ///     subscriptions of this host while they last (specs/Network.md#store-subscriptions). Pass it on the first call: a
    ///     later call does not move the subscriptions already counted.
    /// - Throws: `GesApiError.invalidArgument` when the network has no store of the type that this side owns, when the store is
    ///   served from leases (``useLeases(_:session:)``, ``GesNetworkServerEnd/addLeases(_:)``), or when the
    ///   resolver is a cache (`GesHandleAuthority.cache`), which never makes a side the owner (specs/Language.md#ownership),
    ///   or when the store accepts changes and the party is less than 1, since it authors the other side's change requests.
    public func own(_ type: GesHandleType, resolver: any GesHandleResolver, party: Int = 0, host: GameEventScriptHost? = nil) throws {
        if resolver.authority != .authoritative {
            throw GesApiError.invalidArgument("The side that owns a store reads it from an authoritative source, not a cache.")
        }
        let links = network.views(type.name).map { storeLinks[$0.index] }
        guard let first = links.first, first.owner else { throw Self.noStore(type.name, true) }
        if first.leases != nil { throw GesApiError.invalidArgument("The store of '@\(type.name)' is served from its leases.") }
        if party < 1 && links.contains(where: { $0.store.acceptsChanges }) {
            throw GesApiError.invalidArgument("A store that accepts changes names the other side's party, at least 1, as their author.")
        }
        let subscribed = links.contains { !$0.subscribers.isEmpty }
        let binding = GesHandleBinding(type: first.type, resolver: resolver)
        for link in links {
            link.binding = binding
            link.party = party
            if !subscribed { link.host = host }
        }
        for link in links { serveWaitingSubscriptions(link.store.index, link) }
        // Without a source of the leased type no lease is visible, so now some may be.
        if live, let lease = first.type.leaseTypeName, let view = network.views(lease).first { retestStore(view.index) }
    }

    /// Asks the owner for the index of a module of a store this side receives: the identity and version of each object.
    /// The receiver then requests the entries that are new or changed and drops those no longer listed; a
    /// `GesNetworkEventKind.storeUpdated` event follows. Never throws for the connection's state.
    /// - Parameters:
    ///   - type: The handle type of a store the other side owns.
    ///   - module: The module whose entries are listed, such as `drone`; empty for every entry.
    ///   - projection: The view's name without `:`: a projection, or the state schema for the full state; empty for the full
    ///     state or else the only view (specs/Network.md#choosing-a-view).
    /// - Returns: The send status.
    /// - Throws: `GesApiError.invalidArgument` when the network has no such store that this side receives, or the module name is
    ///   longer than 256 UTF-8 bytes.
    public func fetch(_ type: GesHandleType, module: String, projection: String = "") throws -> GesNetworkSendStatus {
        let (link, index) = try storeLink(type, projection)
        if module.utf8.count > Link.maxModuleBytes { throw GesApiError.invalidArgument("The module name is longer than 256 UTF-8 bytes.") }
        if !live { return .notConnected }
        storeFrame.clear()
        storeFrame.writeByte(Link.indexRequest)
        storeFrame.writeText(module)
        if !hasStoreRoom(storeFrame.length, true) { return .queueFull }
        enqueueStoreFrame(index)
        link.fetches.append(module)
        return .queued
    }

    /// Requests the entries of handles of stores this side receives, as a program's miss does; handles already
    /// requested are skipped. Never throws for the connection's state.
    /// - Parameters:
    ///   - handles: The handles; versions and projections are ignored.
    ///   - projection: The view's name without `:`: a projection, or the state schema for the full state; empty for the full
    ///     state or else the only view (specs/Network.md#choosing-a-view).
    /// - Returns: The send status.
    /// - Throws: `GesApiError.invalidArgument` when a handle's type has no such store this side receives.
    public func resolve(_ handles: [GesHandle], projection: String = "") throws -> GesNetworkSendStatus {
        var links = [Int](repeating: 0, count: handles.count)
        for position in 0..<handles.count { links[position] = try storeIndex(handles[position].typeName, false, projection) }
        if !live { return .notConnected }
        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            link.misses.removeAll(keepingCapacity: true)
            link.missIds.removeAll(keepingCapacity: true)
            for position in 0..<handles.count where links[position] == index { Self.addMiss(link, handles[position]) }
            let status = requestEntries(index, link, true)
            if status != .queued { return status }
        }
        return .queued
    }

    /// The current cache of a store this side receives; each change replaces it by a new store.
    /// - Parameters:
    ///   - type: The handle type of a store the other side owns.
    ///   - projection: The view's name without `:`: a projection, or the state schema for the full state; empty for the full
    ///     state or else the only view (specs/Network.md#choosing-a-view).
    /// - Returns: The cache.
    /// - Throws: `GesApiError.invalidArgument` when the network has no such store that this side receives.
    public func store(_ type: GesHandleType, projection: String = "") throws -> GesStore { try storeLink(type, projection).link.cache }

    /// The resolver a host registers for a handle type this side receives, one for all its views. It answers from the cache of
    /// the view the read handle reads (specs/Network.md#reading-handles); a miss answers missing and requests the entry, so a
    /// later read finds it. A handle that no listed view covers is answered as not visible.
    /// - Parameter type: The handle type of a store the other side owns.
    /// - Returns: The resolver, the same on each call.
    /// - Throws: `GesApiError.invalidArgument` when the network has no store of the type that this side receives.
    public func resolver(_ type: GesHandleType) throws -> any GesHandleResolver {
        let views = network.views(type.name)
        guard let first = views.first, !storeLinks[first.index].owner else { throw Self.noStore(type.name, false) }
        let link = storeLinks[first.index]
        if let resolver = link.resolver { return resolver }
        let resolver = StoreResolver(self, views)
        link.resolver = resolver
        return resolver
    }

    // The store of a view of a type this side receives.
    private func storeLink(_ type: GesHandleType, _ projection: String) throws -> (link: GesNetworkStoreLink, index: Int) {
        let index = try storeIndex(type.name, false, projection)
        return (storeLinks[index], index)
    }

    func storeIndex(_ typeName: String, _ owner: Bool, _ projection: String = "") throws -> Int {
        guard let store = findView(typeName, projection), storeLinks[store.index].owner == owner else { throw Self.noStore(typeName, owner, projection) }
        return store.index
    }

    // The store of exactly the named view, or without a name the full state's, else the only one; nil without it
    // (specs/Network.md#choosing-a-view).
    func findView(_ typeName: String, _ projection: String) -> GesNetworkStore? {
        projection.isEmpty ? network.findStore(typeName) : network.findStore(typeName, projection)
    }

    static func noStore(_ typeName: String, _ owner: Bool, _ projection: String = "") -> GesApiError {
        .invalidArgument("The network has no store of @\(typeName)\(projection.isEmpty ? "" : "(:\(projection))") that this side \(owner ? "owns" : "receives").")
    }

    // Whether a latest slot's message waits for store frames queued before it (specs/Network.md#store-frames).
    func barred(_ slot: GesNetworkLatestSlot) -> Bool { !slot.started && slot.barrier > sendReliable.writtenSerial }

    // The text of a wire error as the close detail of a malformed frame.
    private static func wireMessage(_ error: GesWireError) -> String {
        error.detail.isEmpty ? "\(error.code) at '\(error.path)'" : "\(error.code) at '\(error.path)': \(error.detail)"
    }

    // Handles a complete store frame. False when it closed the connection.
    func receiveStoreFrame(_ index: Int, _ message: UnsafeRawBufferPointer) -> Bool {
        let link = storeLinks[index]
        if message.isEmpty { return fail(GesNetworkCodes.malformed) }
        let kind = message[0]
        if kind == Link.forget {
            if !link.owner { return fail(GesNetworkCodes.malformed) }
            do {
                return try receiveForget(link, Array(message))
            } catch {
                return fail(GesNetworkCodes.malformed)
            }
        }

        if kind == Link.changeRequest || kind == Link.changeAnswer || kind == Link.compensate || kind == Link.compensationAnswer { return receiveChangeFrame(index, link, Array(message)) }
        // Subscribe and unsubscribe frames wait behind deferred requests like them, so the owner keeps their order.
        let request = kind == Link.indexRequest || kind == Link.resolveRequest || kind == Link.subscribe || kind == Link.unsubscribe
        let answer = kind == Link.indexAnswer || kind == Link.entries || kind == Link.subscriptionAnswer || kind == Link.pushed
        if !(request && link.owner) && !(answer && !link.owner) { return fail(GesNetworkCodes.malformed) }
        let bytes = Array(message)
        if request && (link.hasDeferred || sendReliable.byteCount >= maxSendQueue) {
            // The send queue is full: the request waits, counted against the pending receive bytes.
            storeDeferredBytes += Int64(bytes.count)
            if storeDeferredBytes > maxPending { return fail(GesNetworkCodes.queueFull) }
            link.deferred.append(bytes)
            return true
        }

        do {
            if request { return try serveRequest(index, link, bytes) }
            switch kind {
            case Link.indexAnswer: return try receiveIndex(index, link, bytes)
            case Link.subscriptionAnswer: return try receiveSubscriptionAnswer(index, link, bytes)
            case Link.pushed: return try receivePushed(index, link, bytes)
            default: return try receiveEntries(index, link, bytes)
            }
        } catch let error as GesWireError {
            return fail(GesNetworkCodes.malformed, Self.wireMessage(error))
        } catch {
            return fail(GesNetworkCodes.malformed)
        }
    }

    // Serves deferred requests while the send queue has room and sends the resolve requests a full queue left unsent; called
    // before a connected packet is written.
    func serveDeferred() {
        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            if !link.unsent.isEmpty && sendReliable.count < GesNetworkSendQueue.maximumReliable { requestUnsent(index, link) }
            while link.hasDeferred && sendReliable.byteCount < maxSendQueue && state == .connected {
                let message = link.takeDeferred()
                storeDeferredBytes -= Int64(message.count)
                do {
                    if try !serveRequest(index, link, message) { return }
                } catch {
                    fail(GesNetworkCodes.malformed, Self.wireMessage(error))
                    return
                }
            }
        }
    }

    // Owner: reads a request and answers it.
    private func serveRequest(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        if message[0] == Link.subscribe { return try serveSubscribe(index, link, message) }
        if message[0] == Link.unsubscribe { return try serveUnsubscribe(link, message) }
        var cursor = GesWireCursor(Array(message[1...]))
        if message[0] == Link.indexRequest {
            let module = try cursor.readText(Int64(Link.maxModuleBytes))
            if !cursor.atEnd { return fail(GesNetworkCodes.malformed) }
            return serving(link) { try serveIndex(index, link, module) }
        }

        let count = try cursor.readCount(Int64(message.count))
        storeIdentities.removeAll(keepingCapacity: true)
        for _ in 0..<count { storeIdentities.append(try GesEntryDelta.readIdentity(&cursor, link.type)) }
        if !cursor.atEnd { return fail(GesNetworkCodes.malformed) }
        let identities = storeIdentities
        return serving(link) { try serveEntries(index, link, identities, false) }
    }

    // Owner: forgets the entries the receiver evicted from its cache, so later answers send them in full. A forget frame
    // sends nothing, so it never waits for room in the send queue.
    private func receiveForget(_ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let count = try cursor.readCount(Int64(message.count))
        if count == 0 { return fail(GesNetworkCodes.malformed) }
        storeIdentities.removeAll(keepingCapacity: true)
        for _ in 0..<count { storeIdentities.append(try GesEntryDelta.readIdentity(&cursor, link.type)) }
        if !cursor.atEnd { return fail(GesNetworkCodes.malformed) }
        let entries = ownerEntries(link)
        for identity in storeIdentities {
            if let held = link.heldOf(entries.find(.init(GesStore.entryId(identity)))) { unhold(link, held) }
        }
        storeIdentities.removeAll(keepingCapacity: true)
        return true
    }

    // Runs an owner answer: a failing resolver or an entry that fits no frame closes the connection. The detail the peer
    // receives names the type; the error's description stays on this side as the closed event's cause.
    func serving(_ link: GesNetworkStoreLink, _ serve: () throws -> Bool) -> Bool {
        let share = ownerShare
        share?.depth += 1
        defer { share?.leave() }
        do {
            return try serve()
        } catch {
            return failStore(link, error)
        }
    }

    // The description of an error that failed a store: a runtime failure's code and message, followed by the description
    // of the error that caused it, such as the resolver's own; any other error's description.
    static func cause(_ error: any Error) -> String {
        guard let fatal = error as? any GesFatalRuntimeError else { return String(describing: error) }
        let diagnostic = fatal.diagnostic
        return diagnostic.code + ": " + diagnostic.message + (diagnostic.technicalDetails.map { " " + $0 } ?? "")
    }

    // Owner: answers an index request with pages of the identities and versions of the module's visible objects.
    private func serveIndex(_ index: Int, _ link: GesNetworkStoreLink, _ module: String) throws -> Bool {
        storeIdentities.removeAll(keepingCapacity: true)
        storeStates.removeAll(keepingCapacity: true)
        if let binding = link.binding {
            for handle in try listHandles(binding) ?? [] {
                if handle.typeName != link.type.name { throw GesHandleStates.invalidHandles(link.type, "a handle of another type") }
                let identity = handle.withView(.nothing, "")
                if Link.inModule(GesStore.entryId(identity), module) { storeIdentities.append(identity) }
            }

            storeIdentities.sort { GesEntryDelta.compare($0, $1) < 0 }
            var kept = 0
            for position in 0..<storeIdentities.count where kept == 0 || GesEntryDelta.compare(storeIdentities[kept - 1], storeIdentities[position]) != 0 {
                storeIdentities[kept] = storeIdentities[position]
                kept += 1
            }
            storeIdentities.removeSubrange(kept...)
            try resolveStates(link, binding, storeIdentities)
            // Entries no connection holds of objects the resolver no longer lists leave the owner entry table.
            ownerEntries(link).prune(module, Set(storeIdentities.map { GesNetworkStoreLink.Key(GesStore.entryId($0)) }))
        }

        var listed = Set<GesNetworkStoreLink.Key>()
        storeBody.clear()
        storeCount = 0
        let entries = ownerEntries(link)
        for position in 0..<storeIdentities.count {
            let unchanged = storeUnchanged[position]
            if storeOwned[position] == nil && !unchanged { continue }
            let identity = storeIdentities[position]
            let id = GesNetworkStoreLink.Key(GesStore.entryId(identity))
            listed.insert(id)
            storeEntry.clear()
            // An entry the resolver answered unchanged has the entry hash the receiver holds; the table hashes each state once.
            let version = unchanged ? link.heldOf(entries.find(id))!.encoding.hash : try entries.encode(storeOwned[position]!).hash
            GesEntryDelta.writeIndexItem(storeEntry, identity, version)
            if storeBody.length + storeEntry.length + Link.headerBytes + Link.maxModuleBytes + 2 > link.frameLimit && !writeIndexPage(index, module, false) { return false }
            storeBody.writeBytes(storeEntry.bytes[0..<storeEntry.length])
            storeCount += 1
        }

        // The receiver drops what the index no longer lists, so the owner forgets it too.
        let forgotten = link.held.values.filter { Link.inModule($0.slot.id.text, module) && !listed.contains($0.slot.id) }
        for held in forgotten { unhold(link, held) }
        return writeIndexPage(index, module, true)
    }

    private func writeIndexPage(_ index: Int, _ module: String, _ final: Bool) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(Link.indexAnswer)
        storeFrame.writeText(module)
        storeFrame.writeByte(final ? 1 : 0)
        storeFrame.writeVarint(UInt64(storeCount))
        storeFrame.writeBytes(storeBody.bytes[0..<storeBody.length])
        storeBody.clear()
        storeCount = 0
        return enqueueOwnerFrame(index)
    }

    // Owner: answers identities with entries: their states in full or as deltas against what the receiver holds, or
    // markers. Sending state and pushes write only entries the receiver lacks or holds at another version, and markers
    // only for entries it holds. A push writes pushed pages (kind 12), whose last is final; resolved tells that
    // storeStates holds the states.
    func serveEntries(
        _ index: Int,
        _ link: GesNetworkStoreLink,
        _ identities: [GesHandle],
        _ changedOnly: Bool,
        _ kind: UInt8 = Link.entries,
        resolved: Bool = false
    ) throws -> Bool {
        if identities.isEmpty { return true }
        // Without a resolver every object answers missing.
        let bound = link.binding != nil
        if !resolved, let binding = link.binding { try resolveStates(link, binding, identities) }

        let entries = ownerEntries(link)
        storeBody.clear()
        storeCount = 0
        var written = false
        for position in 0..<identities.count {
            let identity = identities[position]
            let unchanged = bound && storeUnchanged[position]
            let owned = bound ? storeOwned[position] : nil
            let notVisible = bound && storeStates[position].notVisible
            let answer = bound ? storeStates[position].answerVersion : .nothing
            let id = GesNetworkStoreLink.Key(GesStore.entryId(identity))
            var slot = entries.find(id)
            guard let entry = try putEntry(link, entries, identity, id, &slot, link.heldOf(slot), notVisible, answer, unchanged, owned, changedOnly, nil) else { continue }
            if entry.count + Link.headerBytes > link.frameLimit { return fail(GesNetworkCodes.storeFailed, link.type.name) }
            if storeBody.length + entry.count + Link.headerBytes > link.frameLimit && !writeEntriesPage(index, kind, false) { return false }
            storeBody.writeBytes(entry)
            storeCount += 1
            written = true
        }

        return storeCount == 0 && (kind == Link.entries || !written) || writeEntriesPage(index, kind, true)
    }

    // The answer for one identity, which the held map then records: a marker, or the entry record the owner entry table wrote
    // once for the base the receiver holds (specs/Network.md#push-work). Nil when a changed-only answer leaves the entry as the
    // receiver holds it. The slot is the identity's in the table, nil when no connection holds it, and held what the receiver
    // holds of it; an entry the receiver takes takes the slot. A push passes its group's entry, whose record of the last base
    // written answers the members that hold the same base.
    func putEntry(
        _ link: GesNetworkStoreLink,
        _ entries: GesNetworkOwnerEntries,
        _ identity: GesHandle,
        _ id: GesNetworkStoreLink.Key,
        _ slot: inout GesNetworkOwnerSlot?,
        _ held: GesNetworkHeld?,
        _ notVisible: Bool,
        _ answerVersion: GesValue,
        _ unchanged: Bool,
        _ owned: GesNetworkOwnedState?,
        _ changedOnly: Bool,
        _ pushed: GesNetworkPushEntry?
    ) throws -> ArraySlice<UInt8>? {
        storeEntry.clear()
        if unchanged {
            // The resolver answered unchanged against the version the receiver's entry carries: nothing to hash or encode.
            if changedOnly { return nil }
            GesEntryDelta.writeMarker(storeEntry, identity, .unchanged)
            return storeEntry.bytes[0..<storeEntry.length]
        }
        guard let owned else {
            if let held {
                if sendingState { stateUndo.append((link, held, true, held.encoding, held.answer)) }
                unhold(link, held)
            } else if changedOnly {
                return nil
            }
            GesEntryDelta.writeMarker(storeEntry, identity, notVisible ? .notVisible : .missing)
            return storeEntry.bytes[0..<storeEntry.length]
        }
        let encoding = try entries.encode(owned)
        if let held, held.encoding === encoding || held.encoding.hash == encoding.hash {
            // A party change resolved without the held version: the entry keeps the version answered now.
            if retesting { held.answer = answerVersion }
            // Equal bytes under another encoding object: the held map takes the table's current one, so the reference fast
            // path and the group memo hit for this connection and the older bytes can go. A send taken back needs no undo
            // record for it, because both encodings describe the bytes the receiver holds.
            held.encoding = encoding
            if changedOnly { return nil }
            GesEntryDelta.writeMarker(storeEntry, identity, .unchanged)
            return storeEntry.bytes[0..<storeEntry.length]
        }
        let base = held?.encoding
        let bytes: [UInt8]
        if let pushed, let memo = pushed.memoRecord, pushed.memoOwned === owned, pushed.memoBase === base {
            bytes = memo
        } else {
            bytes = try entries.written(owned, base)
            if let pushed {
                pushed.memoOwned = owned
                pushed.memoBase = base
                pushed.memoRecord = bytes
            }
        }
        // The held map references the table's encoding, which lives on while some connection holds it.
        if let held {
            if sendingState { stateUndo.append((link, held, true, held.encoding, held.answer)) }
            held.encoding = encoding
            held.answer = answerVersion
        } else {
            let taken = slot.flatMap { $0.removed ? nil : $0 } ?? entries.take(id, identity)
            slot = taken
            let held = GesNetworkHeld(taken, encoding, answerVersion)
            GesNetworkOwnerEntries.hold(taken)
            link.held[taken.number] = held
            if sendingState { stateUndo.append((link, held, false, encoding, answerVersion)) }
        }
        return bytes[...]
    }

    // The owner entry table of a store this side owns.
    func ownerEntries(_ link: GesNetworkStoreLink) -> GesNetworkOwnerEntries {
        if ownerShare == nil { ownerShare = GesNetworkOwnerShare() }
        return ownerShare!.entries(link.store, frameLimit: link.frameLimit)
    }

    // Owner: what the receiver holds of an entry, by entry id; nil when it holds none.
    func heldOf(_ link: GesNetworkStoreLink, _ id: GesNetworkStoreLink.Key) -> GesNetworkHeld? {
        link.heldOf(ownerEntries(link).find(id))
    }

    // Owner: forgets an entry the receiver no longer holds, and counts it off in the owner entry table.
    private func unhold(_ link: GesNetworkStoreLink, _ held: GesNetworkHeld) {
        if link.held.removeValue(forKey: held.slot.number) != nil { ownerEntries(link).release(held.slot) }
    }

    // Owner: forgets every entry the receiver holds, when the session that held them ends.
    func unholdAll() {
        for link in storeLinks where !link.held.isEmpty {
            let entries = ownerEntries(link)
            for held in link.held.values { entries.release(held.slot) }
            link.held.removeAll()
        }
    }

    // The entry hash of an encoded view state (specs/Schemas.md#entry-deltas), with the connection's SHA-256.
    func entryHash(_ encoded: [UInt8]) -> GesHash32 {
        if sha256 == nil { sha256 = GesSha256() }
        return GesEntryDelta.entryHash(sha256!, encoded)
    }

    func writeEntriesPage(_ index: Int, _ kind: UInt8, _ final: Bool) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(kind)
        if kind == Link.pushed { storeFrame.writeByte(final ? 1 : 0) }
        storeFrame.writeVarint(UInt64(storeCount))
        storeFrame.writeBytes(storeBody.bytes[0..<storeBody.length])
        storeBody.clear()
        storeCount = 0
        return enqueueOwnerFrame(index)
    }

    // Asks the resolver for the handles it lists, nil when it cannot list them; a party change from inside it is a usage error.
    func listHandles(_ binding: GesHandleBinding) throws -> [GesHandle]? {
        resolverDepth += 1
        defer { resolverDepth -= 1 }
        return try GesHandleStates.handles(binding, nil)
    }

    // Asks the resolver for the states of the identities at once and checks each answer into storeStates. Each call passes the
    // version the resolver answered for the entry the receiver holds, unless withoutHeld, and the connection's party values;
    // an unchanged answer marks it in storeUnchanged. A store with a visibility rule tests it on each state the resolver
    // answered (specs/Network.md#visibility-rules): an entry the rule does not show is not visible.
    func resolveStates(_ link: GesNetworkStoreLink, _ binding: GesHandleBinding, _ identities: [GesHandle], withoutHeld: Bool = false) throws {
        storeStates.removeAll(keepingCapacity: true)
        storeUnchanged.removeAll(keepingCapacity: true)
        storeOwned.removeAll(keepingCapacity: true)
        if identities.isEmpty { return }
        try answerStates(link, binding, identities, withoutHeld: withoutHeld)
        if link.leaseRoot != nil { try hideLeases(link, identities) }
    }

    private func answerStates(_ link: GesNetworkStoreLink, _ binding: GesHandleBinding, _ identities: [GesHandle], withoutHeld: Bool) throws {
        defer { storeBatch.end() }
        let entries = ownerEntries(link)
        for identity in identities {
            let held = withoutHeld ? .nothing : link.heldOf(entries.find(.init(GesStore.entryId(identity))))?.answer ?? .nothing
            _ = storeBatch.add(identity, link.type, link.asked, link.party, heldVersion: held, partyValues: partyValues)
        }
        resolverDepth += 1
        defer { resolverDepth -= 1 }
        try GesHandleStates.resolveMany(binding, storeBatch)
        let modelChecks = link.host?.modelChecks ?? false
        for position in 0..<storeBatch.count {
            let call = storeBatch[position]
            var full: GesHandleState?
            let (state, owned) = try checked(link, entries, call, .init(GesStore.entryId(call.handle)), modelChecks, &full)
            storeUnchanged.append(call.answer == .unchanged)
            storeStates.append(state)
            storeOwned.append(owned)
        }
    }

    // Checks a resolver's answer through the owner entry table and applies the visibility rule with this connection's party
    // values: an object outside the rule of a filtered projection exists but is not part of the view, and an entry the rule
    // does not show is not visible; both travel as notVisible, without an owned state. The views of a type share the full check
    // of one answer through `full`.
    func checked(
        _ link: GesNetworkStoreLink,
        _ entries: GesNetworkOwnerEntries,
        _ call: GesHandleResolveCall,
        _ id: GesNetworkStoreLink.Key,
        _ modelChecks: Bool,
        _ full: inout GesHandleState?
    ) throws -> (GesHandleState, GesNetworkOwnedState?) {
        var (state, owned) = try entries.check(call, id, modelChecks: modelChecks, &full)
        if state.state.isNothing && (call.answer == .state || call.answer == .document || call.answer == .model) {
            state.notVisible = true
            owned = nil
        } else if link.store.hasVisibilityRule, !state.state.isNothing, try !shown(link, call.handle, state) {
            state = GesHandleStates.notVisibleState
            owned = nil
        }
        return (state, owned)
    }

    // Whether the visibility rule of an owned store shows an entry to the connection's party, or with `changing` its rule for
    // changes lets the party change it: it reads the full state, which a resolver that answered with the view's Record did not
    // give.
    func shown(_ link: GesNetworkStoreLink, _ handle: GesHandle, _ state: GesHandleState, changing: Bool = false) throws -> Bool {
        let full = link.projection == nil ? state.state : state.full
        if full.isNothing {
            throw GesHandleStates.invalidState(
                "The resolver of @\(link.type.name) answered with :\(link.store.view.name); a store with a rule needs the full state.",
                handle.description
            )
        }
        return changing
            ? GesSchemaValues.changes(link.store, state: full, handle: handle, party: partyMap, scope: ruleScope)
            : GesSchemaValues.shows(link.store, state: full, handle: handle, party: partyMap, scope: ruleScope)
    }

    // Owner: queues an answer frame; only the count of reliable messages limits it, since the request was let in. The frames
    // of a send's companion state are checked together with the send (sendState).
    func enqueueOwnerFrame(_ index: Int) -> Bool {
        if !sendingState && sendReliable.count >= GesNetworkSendQueue.maximumReliable { return fail(GesNetworkCodes.queueFull) }
        enqueueStoreFrame(index)
        return true
    }

    // Queues the store frame on the store's channel.
    func enqueueStoreFrame(_ index: Int) {
        let length = storeFrame.length
        storeFrame.bytes.withUnsafeBytes { sendReliable.enqueue(routeCount + index, UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
        storeBarrier = sendReliable.nextSerial
    }

    // Whether the reliable queue takes another message of the length; strict also applies the byte limit.
    func hasStoreRoom(_ length: Int, _ strict: Bool) -> Bool {
        sendReliable.count < GesNetworkSendQueue.maximumReliable && (!strict || sendReliable.byteCount + Int64(length) <= maxSendQueue)
    }

    // Receiver: collects a page of an index answer; the final page compares the index with the cache.
    private func receiveIndex(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let module = try cursor.readText(Int64(Link.maxModuleBytes))
        let final = try cursor.readByte()
        guard final <= 1, let fetch = link.firstFetch, fetch.utf8.elementsEqual(module.utf8) else { return fail(GesNetworkCodes.malformed) }
        let count = try cursor.readCount(Int64(message.count))
        for _ in 0..<count {
            let item = try GesEntryDelta.readIndexItem(&cursor, link.type)
            if !Link.inModule(GesStore.entryId(item.identity), module) { return fail(GesNetworkCodes.malformed) }
            if let last = link.indexItems.last, GesEntryDelta.compare(last.identity, item.identity) >= 0 { return fail(GesNetworkCodes.malformed) }
            link.indexItems.append(item)
        }

        if !cursor.atEnd { return fail(GesNetworkCodes.malformed) }
        // The items of an unfinished index count against the cache bytes.
        link.indexBytes += Int64(message.count)
        storeIndexBytes += Int64(message.count)
        if storeBytes + storeIndexBytes > maxStoreBytes { return fail(GesNetworkCodes.queueFull) }
        if final == 0 { return true }

        link.completeFetch()
        storeIndexBytes -= link.indexBytes
        link.indexBytes = 0
        let entries = module.isEmpty ? link.cache.entries : link.cache.module(module)
        var cached: [GesEntryItem] = []
        cached.reserveCapacity(entries.count)
        for entry in entries { cached.append(GesEntryItem(entry.handle.withView(.nothing, ""), entry.entryHash, .nothing, nil)) }
        cached.sort { GesEntryDelta.compare($0.identity, $1.identity) < 0 }
        storeChanges.removeAll(keepingCapacity: true)
        GesEntryDelta.diff(cached, link.indexItems, &storeChanges)
        link.indexItems.removeAll(keepingCapacity: true)

        var removes: [String] = []
        var removedIds = Set<GesNetworkStoreLink.Key>()
        var removed: [GesStoreRemoval] = []
        link.misses.removeAll(keepingCapacity: true)
        for change in storeChanges {
            if change.kind == .removed {
                let id = GesStore.entryId(change.baseline!.identity)
                if removedIds.insert(.init(id)).inserted {
                    removes.append(id)
                    removed.append(GesStoreRemoval(handle: change.baseline!.identity, reason: .unlisted))
                }
            } else {
                Self.addMiss(link, change.current!.identity)
            }
        }

        let requested = link.misses.count
        if requestEntries(index, link, false) != .queued { return fail(GesNetworkCodes.queueFull) }
        if !removes.isEmpty && !applyCache(link, [], removes) { return false }
        if removes.isEmpty && requested > 0 { return true }
        removed.sort { GesEntryDelta.compare($0.handle, $1.handle) < 0 }
        return addStoreUpdated(index, [], [], [], removed)
    }

    // Receiver: applies a page of entries to the cache.
    private func receiveEntries(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) throws -> Bool {
        let received = ReceivedEntries()
        link.misses.removeAll(keepingCapacity: true)
        link.missIds.removeAll(keepingCapacity: true)
        return try readEntries(link, message, 1, received) && applyEntries(index, link, received, false)
    }

    // The entries of one entries frame or of the pages of one pushed frame, applied to the cache at once: the entries put
    // in arrival order of their first put, and the identities removed by id.
    final class ReceivedEntries {
        var puts: [GesStoreEntry?] = []
        var putIndex: [GesNetworkStoreLink.Key: Int] = [:]
        var removes: [GesNetworkStoreLink.Key: GesStoreRemoval] = [:]
        var arrived = false
    }

    // Receiver: reads the count and the entries of a page from the offset into the received entries. False when it closed
    // the connection.
    func readEntries(_ link: GesNetworkStoreLink, _ message: [UInt8], _ offset: Int, _ received: ReceivedEntries) throws -> Bool {
        var cursor = GesWireCursor(Array(message[offset...]))
        let count = try cursor.readCount(Int64(message.count - offset))
        for _ in 0..<count {
            let entry = try GesEntryDelta.readEntry(&cursor, link.type, Int64(link.frameLimit), hidesVersion: link.store.hidesVersion)
            let text = GesStore.entryId(entry.identity)
            let id = GesNetworkStoreLink.Key(text)
            link.requested.remove(id)
            if link.awaited.contains(id) { received.arrived = true }
            switch entry.form {
            case .unchanged:
                // The owner sent it before it read a forget frame: the receiver requests the entry again.
                if received.putIndex[id] == nil && (received.removes[id] != nil || link.cache[text] == nil) { Self.addMiss(link, entry.identity) }
            case .removed, .missing, .notVisible:
                if let position = received.putIndex.removeValue(forKey: id) { received.puts[position] = nil }
                received.removes[id] = GesStoreRemoval(handle: entry.identity, reason: entry.form == .missing ? .missing : entry.form == .notVisible ? .notVisible : .removed)
                link.forgotten.remove(id)
            case .full, .delta:
                let baseline: [UInt8]?
                if let position = received.putIndex[id], let put = received.puts[position] {
                    baseline = put.encoded
                } else {
                    baseline = received.removes[id] != nil ? nil : link.cache[text]?.encoded
                }
                if entry.form == .delta && baseline == nil && link.forgotten.contains(id) {
                    // A delta against an evicted entry, sent before the owner read the forget frame: requested again.
                    Self.addMiss(link, entry.identity)
                    break
                }

                link.forgotten.remove(id)
                // The entry hash covers the bytes the receiver rebuilt, checked before they are decoded.
                let encoded = try GesEntryDelta.encoding(link.store.boundView, entry, baseline, &link.deltaScratch)
                if entryHash(encoded) != entry.version { return fail(GesNetworkCodes.malformed, "An entry's hash differs.") }
                let value = try GesEntryDelta.decode(link.store.boundView, encoded)
                let handle = entry.identity.withView(entry.native, "")
                let put = GesStoreEntry(id: text, handle: handle, value: value, origin: Self.networkOrigin, entryHash: entry.version, native: entry.native, encoded: encoded)
                if let position = received.putIndex[id] {
                    received.puts[position] = put
                } else {
                    received.putIndex[id] = received.puts.count
                    received.puts.append(put)
                }
                received.removes.removeValue(forKey: id)
            }
        }

        return cursor.atEnd || fail(GesNetworkCodes.malformed)
    }

    // Receiver: requests what the entries left missing, applies them to the cache and reports the update with the changes
    // the cache watchers hear (specs/Network.md#store-subscriptions): a pushed frame creates, changes and removes entries,
    // a fill only changes entries whose content hash differs and that no unanswered subscription covers, whose acceptance
    // takes the watches' membership from the initial state instead.
    func applyEntries(_ index: Int, _ link: GesNetworkStoreLink, _ received: ReceivedEntries, _ pushed: Bool) -> Bool {
        if !link.misses.isEmpty && requestEntries(index, link, false) != .queued { return fail(GesNetworkCodes.queueFull) }
        if received.arrived { Self.notifyWaiters(link) }
        let entries = received.puts.compactMap { $0 }
        if entries.isEmpty && received.removes.isEmpty { return true }
        var changes: [GesHandleChange] = []
        // A change names its view only where the type has several, so a host tells them apart.
        let projection = network.views(link.store.type.name).count > 1 ? link.store.projection?.name ?? "" : ""
        var added: [GesHandle] = []
        var changed: [GesHandle] = []
        var removed: [GesStoreRemoval] = []
        for put in entries {
            let cached = link.cache[put.id]
            let identity = put.handle.withView(.nothing, "")
            if cached == nil {
                added.append(identity)
            } else if cached!.entryHash != put.entryHash {
                changed.append(identity)
            }
            if cached.map({ $0.entryHash != put.entryHash && (pushed || !Self.unanswered(link, identity)) }) ?? pushed {
                changes.append(GesHandleChange(kind: cached == nil ? .created : .changed, handle: identity, projection: projection))
            }
        }
        // An entry the cache lacks is reported only when the owner answered it notVisible for an unanswered subscription,
        // such as the initial state of an entry subscription to an entry that is not visible.
        for (id, removal) in received.removes where link.cache[id.text] != nil || !pushed && removal.reason == .notVisible && Self.unanswered(link, removal.handle) {
            removed.append(removal)
            if pushed { changes.append(GesHandleChange(kind: .removed, handle: removal.handle, projection: projection)) }
        }
        changes.sort { GesEntryDelta.compare($0.handle, $1.handle) < 0 }
        added.sort { GesEntryDelta.compare($0, $1) < 0 }
        changed.sort { GesEntryDelta.compare($0, $1) < 0 }
        removed.sort { GesEntryDelta.compare($0.handle, $1.handle) < 0 }
        return applyCache(link, entries, received.removes.keys.map(\.text)) && addStoreUpdated(index, changes, added, changed, removed)
    }

    // Reports a receiver store's update with the changes its watchers hear and the cache view
    // (specs/Network.md#cache-updates), whose evicted entries the last apply left in storeEvicted.
    func addStoreUpdated(_ index: Int, _ changes: [GesHandleChange], _ added: [GesHandle], _ changed: [GesHandle], _ removed: [GesStoreRemoval]) -> Bool {
        let empty = changes.isEmpty && added.isEmpty && changed.isEmpty && removed.isEmpty && storeEvicted.isEmpty
        let update = empty ? nil : GesNetworkStoreUpdate(changes, added, changed, removed, storeEvicted)
        storeEvicted.removeAll(keepingCapacity: true)
        return reserveEvent(.storeUpdated, index, 0, .none, "", "", false, -1, 0, 0, update: update) != nil || fail(GesNetworkCodes.queueFull)
    }

    // Replaces the cache by one with the entries put and removed, within the limit of the cache bytes.
    private func applyCache(_ link: GesNetworkStoreLink, _ puts: [GesStoreEntry], _ removes: [String]) -> Bool {
        var bytes: Int64 = 0
        for put in puts { bytes += Int64(put.encoded!.count - (link.cache[put.id]?.encoded?.count ?? 0)) }
        for id in removes { bytes -= Int64(link.cache[id]?.encoded?.count ?? 0) }
        storeEvicted.removeAll(keepingCapacity: true)
        // When only subscribed entries could free the bytes, the newest subscription is refused with limit and eviction
        // tried again.
        var excess = storeBytes + storeIndexBytes + bytes - maxStoreBytes
        while excess > 0 && !evict(link, puts, removes, excess) {
            if state != .connected { return false }
            if !refuseNewestSubscription() { return state == .connected && fail(GesNetworkCodes.queueFull, "The store caches exceed their limit.") }
            excess = storeBytes + storeIndexBytes + bytes - maxStoreBytes
        }
        storeBytes += bytes
        link.bytes += bytes
        link.cache = link.cache.apply(puts, removes)
        for id in removes { link.uses.removeValue(forKey: .init(id)) }
        for put in puts {
            storeClock += 1
            link.uses[.init(put.id)] = storeClock
        }
        return true
    }

    // Receiver: tells the waiters of held messages that answers have arrived; each asks again at its host's next frame.
    fileprivate static func notifyWaiters(_ link: GesNetworkStoreLink) {
        if link.waiters.isEmpty { return }
        let waiters = link.waiters
        link.waiters.removeAll()
        for waiter in waiters { waiter.arrived() }
    }

    // Receiver: a closed connection answers from the cache, so every held message is asked again.
    func notifyStoreWaiters() {
        for link in storeLinks {
            link.awaited.removeAll()
            link.unsent.removeAll()
            link.unsentIds.removeAll()
            Self.notifyWaiters(link)
        }
    }

    // Receiver: evicts the least recently read or received cache entries until the bytes fit the limit again
    // (specs/Network.md#cache-eviction) and forgets them towards the owner. Entries a held message waits for, entries
    // requested and not yet answered, entries a subscription covers and the entries being put are kept. False when that
    // does not free enough.
    // Receiver: makes room for the pending pages counted against the cache bytes, as an apply does: evicts entries and, when
    // only subscribed entries could free the bytes, refuses the newest subscription with limit. False when the connection closed.
    func fitPendingStoreBytes() -> Bool {
        var excess = storeBytes + storeIndexBytes - maxStoreBytes
        while excess > 0 && !evict(nil, [], [], excess) {
            if state != .connected { return false }
            if !refuseNewestSubscription() { return state == .connected && fail(GesNetworkCodes.queueFull, "The store caches exceed their limit.") }
            excess = storeBytes + storeIndexBytes - maxStoreBytes
        }
        return true
    }

    private func evict(_ current: GesNetworkStoreLink?, _ puts: [GesStoreEntry], _ removes: [String], _ excess: Int64) -> Bool {
        var kept = Set<GesNetworkStoreLink.Key>()
        for put in puts { kept.insert(.init(put.id)) }
        for id in removes { kept.insert(.init(id)) }
        var candidates: [(use: Int64, index: Int, entry: GesStoreEntry)] = []
        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            if link.owner { continue }
            for entry in link.cache.entries {
                let id = GesNetworkStoreLink.Key(entry.id)
                if link.awaited.contains(id) || link.requested.contains(id) { continue }
                if !link.subscriptions.isEmpty && Self.subscribed(link, entry.handle.withView(.nothing, ""), false) { continue }
                if link === current && kept.contains(id) { continue }
                candidates.append((link.uses[id] ?? 0, index, entry))
            }
        }

        candidates.sort { left, right in
            if left.use != right.use { return left.use < right.use }
            if left.index != right.index { return left.index < right.index }
            return GesStore.idLess(left.entry.id, right.entry.id)
        }

        var freed: Int64 = 0
        var chosen = 0
        while freed < excess && chosen < candidates.count {
            freed += Int64(candidates[chosen].entry.encoded?.count ?? 0)
            chosen += 1
        }
        if freed < excess { return false }

        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            var evicted: [String] = []
            storeIdentities.removeAll(keepingCapacity: true)
            for position in 0..<chosen where candidates[position].index == index {
                let entry = candidates[position].entry
                evicted.append(entry.id)
                storeIdentities.append(entry.handle.withView(.nothing, ""))
            }

            if evicted.isEmpty { continue }
            storeIdentities.sort()
            let identities = storeIdentities.map { GesStoreRemoval(handle: $0, reason: .evicted) }
            if !writeForget(index, link) { return false }
            var bytes: Int64 = 0
            for id in evicted {
                bytes += Int64(link.cache[id]?.encoded?.count ?? 0)
                link.uses.removeValue(forKey: .init(id))
                link.forgotten.insert(.init(id))
            }

            storeBytes -= bytes
            link.bytes -= bytes
            link.cache = link.cache.apply([], evicted)
            if link === current {
                storeEvicted.append(contentsOf: identities)
            } else if reserveEvent(.storeUpdated, index, 0, .none, "", "", false, -1, 0, 0, update: GesNetworkStoreUpdate([], [], [], [], identities)) == nil {
                return false
            }
        }

        return true
    }

    // Receiver: queues forget frames for the identities in storeIdentities, in pages; only the count of reliable messages
    // limits them.
    private func writeForget(_ index: Int, _ link: GesNetworkStoreLink) -> Bool {
        storeBody.clear()
        storeCount = 0
        for identity in storeIdentities {
            storeEntry.clear()
            GesEntryDelta.writeIdentity(storeEntry, identity)
            if storeBody.length + storeEntry.length + Link.headerBytes > link.frameLimit && !writeForgetPage(index) { return false }
            storeBody.writeBytes(storeEntry.bytes[0..<storeEntry.length])
            storeCount += 1
        }

        storeIdentities.removeAll(keepingCapacity: true)
        return storeCount == 0 || writeForgetPage(index)
    }

    private func writeForgetPage(_ index: Int) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(Link.forget)
        storeFrame.writeVarint(UInt64(storeCount))
        storeFrame.writeBytes(storeBody.bytes[0..<storeBody.length])
        storeBody.clear()
        storeCount = 0
        if !hasStoreRoom(storeFrame.length, false) { return false }
        enqueueStoreFrame(index)
        return true
    }

    // Receiver: requests the identities a full send queue left unsent; those that still find no room keep waiting.
    private func requestUnsent(_ index: Int, _ link: GesNetworkStoreLink) {
        link.misses.removeAll(keepingCapacity: true)
        link.missIds.removeAll(keepingCapacity: true)
        for identity in link.unsent { Self.addMiss(link, identity) }
        link.unsent.removeAll(keepingCapacity: true)
        link.unsentIds.removeAll(keepingCapacity: true)
        if !link.misses.isEmpty { _ = requestEntries(index, link, false, keepUnsent: true) }
    }

    // Receiver: notes an identity to request unless it is requested already.
    fileprivate static func addMiss(_ link: GesNetworkStoreLink, _ handle: GesHandle) {
        // The owner would refuse an id of several values that is not spelled canonically; it names no entry.
        if !link.type.takesId(handle) { return }
        let identity = handle.withView(.nothing, "")
        let id = GesNetworkStoreLink.Key(GesStore.entryId(identity))
        if link.requested.contains(id) || !link.missIds.insert(id).inserted { return }
        link.misses.append(identity)
    }

    // Receiver: sends resolve requests for the noted misses in pages and marks them requested; strict applies the byte
    // limit of the send queue. Misses that find no room stay unrequested, or with keepUnsent wait in the link's unsent
    // identities.
    fileprivate func requestEntries(_ index: Int, _ link: GesNetworkStoreLink, _ strict: Bool, keepUnsent: Bool = false) -> GesNetworkSendStatus {
        var first = 0
        var status = GesNetworkSendStatus.queueFull
        defer {
            if status != .queued && keepUnsent {
                for position in first..<link.misses.count where link.unsentIds.insert(.init(GesStore.entryId(link.misses[position]))).inserted {
                    link.unsent.append(link.misses[position])
                }
            }

            link.misses.removeAll(keepingCapacity: true)
            link.missIds.removeAll(keepingCapacity: true)
        }
        storeBody.clear()
        storeCount = 0
        for position in 0..<link.misses.count {
            storeEntry.clear()
            GesEntryDelta.writeIdentity(storeEntry, link.misses[position])
            if storeBody.length + storeEntry.length + Link.headerBytes > link.frameLimit {
                if !writeRequestPage(index, link, first, position, strict) { return status }
                first = position
            }

            storeBody.writeBytes(storeEntry.bytes[0..<storeEntry.length])
            storeCount += 1
        }

        if storeCount > 0 && !writeRequestPage(index, link, first, link.misses.count, strict) { return status }
        status = .queued
        return status
    }

    private func writeRequestPage(_ index: Int, _ link: GesNetworkStoreLink, _ first: Int, _ end: Int, _ strict: Bool) -> Bool {
        storeFrame.clear()
        storeFrame.writeByte(Link.resolveRequest)
        storeFrame.writeVarint(UInt64(storeCount))
        storeFrame.writeBytes(storeBody.bytes[0..<storeBody.length])
        storeBody.clear()
        storeCount = 0
        if !hasStoreRoom(storeFrame.length, strict) { return false }
        enqueueStoreFrame(index)
        for position in first..<end { link.requested.insert(.init(GesStore.entryId(link.misses[position]))) }
        return true
    }

    // Sending state (specs/Network.md#sending-state): before a value on a route that carries state is queued, the owner
    // queues the entries of the handles it names that the receiver lacks or holds at another version. The frames and the
    // reliable messages and bytes the send adds after them must fit the send queue; otherwise the frames are taken back and
    // the send is refused. Queued, queueFull, or notConnected when it closed the connection.
    func sendState(_ route: Int, _ payload: UnsafeRawBufferPointer, _ messages: Int, _ bytes: Int64) -> GesNetworkSendStatus {
        if storeLinks.isEmpty || !network.carriesState(route) { return .queued }
        let value: GesValue
        do {
            value = try GesSchemaValues.decode(network.roots[route], Array(payload), byteLimit: payload.count, handleViews: network.severalViews).value
        } catch {
            // A payload that does not decode carries no state; the receiver rejects it.
            return .queued
        }

        var pending = [value]
        while let current = pending.popLast() {
            switch current.valueKind {
            case .handle:
                if let handle = current.handleValue { noteSent(handle) }
            case .list:
                for item in current.asList where item.mayHoldHandle { pending.append(item) }
            case .message:
                guard let message = current.messageValue else { break }
                for position in 0..<message.arguments.count {
                    let argument = message.arguments.valueAt(position)
                    if argument.mayHoldHandle { pending.append(argument) }
                }
            case .map, .custom:
                guard let map = current.asMap else { break }
                for position in 0..<map.length {
                    if let key = map.handleKey(at: position) { noteSent(key) }
                    let item = map.value(at: position)
                    if item.mayHoldHandle { pending.append(item) }
                }
            default:
                break
            }
        }

        let count = sendReliable.count
        let barrier = storeBarrier
        sendingState = true
        let share = ownerShare
        share?.depth += 1
        defer {
            sendingState = false
            stateUndo.removeAll(keepingCapacity: true)
            share?.leave()
        }
        if !sendMisses() { return .notConnected }
        if sendReliable.count == count { return .queued }
        if sendReliable.count + messages <= GesNetworkSendQueue.maximumReliable && sendReliable.byteCount + bytes <= maxSendQueue { return .queued }
        sendReliable.truncate(count)
        storeBarrier = barrier
        for (link, holding, held, encoding, answer) in stateUndo.reversed() {
            if !held {
                unhold(link, holding)
            } else if let current = link.heldOf(holding.slot) {
                current.encoding = encoding
                current.answer = answer
            } else {
                // The send took the entry back; the slot it held may have left the table with it.
                let slot = holding.slot.removed ? ownerEntries(link).take(holding.slot.id, holding.slot.identity) : holding.slot
                GesNetworkOwnerEntries.hold(slot)
                link.held[slot.number] = GesNetworkHeld(slot, encoding, answer)
            }
        }
        return .queueFull
    }

    // Owner: sends the entries the sent handles named that the parties do not hold yet.
    private func sendMisses() -> Bool {
        for index in 0..<storeLinks.count {
            let link = storeLinks[index]
            if link.misses.isEmpty { continue }
            link.misses.sort { GesEntryDelta.compare($0, $1) < 0 }
            let identities = link.misses
            link.misses.removeAll(keepingCapacity: true)
            link.missIds.removeAll(keepingCapacity: true)
            if !serving(link, { try serveEntries(index, link, identities, true) }) { return false }
        }
        return true
    }

    // Notes a sent handle whose store this side owns with sending state.
    private func noteSent(_ handle: GesHandle) {
        guard let store = network.readStore(handle) else { return }
        let link = storeLinks[store.index]
        if !link.owner || !store.sendsState || link.binding == nil { return }
        let identity = handle.withView(.nothing, "")
        if link.missIds.insert(.init(GesStore.entryId(identity))).inserted { link.misses.append(identity) }
    }
}

// The resolver a host registers for a type this side receives: it answers each call from the cache of the view the call's
// projection reads and requests there what it misses. It holds its connection weakly, since the connection keeps it.
private final class StoreResolver: GesHandleResolver {
    private weak var connection: GesNetworkConnection?
    private let views: [GesNetworkStore]

    init(_ connection: GesNetworkConnection, _ views: [GesNetworkStore]) {
        self.connection = connection
        self.views = views
    }

    func resolve(_ call: GesHandleResolveCall) throws {
        guard let connection else { return try call.setMissing() }
        try answer(connection, call)
        request(connection)
    }

    func resolveMany(_ batch: GesHandleResolveBatch) throws {
        guard let connection else {
            for position in 0..<batch.count { try batch[position].setMissing() }
            return
        }
        for position in 0..<batch.count { try answer(connection, batch[position]) }
        request(connection)
    }

    // Without a projection the unnamed view lists; without the full state among several views nothing is listed.
    func handles(root: GesHandle?) throws -> [GesHandle]? { try handles(root: root, projection: "") }

    var hasViews: Bool { views.count > 1 }

    func handles(root: GesHandle?, projection: String) throws -> [GesHandle]? {
        guard let connection, let store = connection.network.readStore(views[0].type.name, projection) else { return nil }
        return connection.storeLinks[store.index].cache.handles(root: root)
    }

    var authority: GesHandleAuthority { .cache }

    func contains(_ handle: GesHandle) throws -> Bool? {
        guard let connection, let store = views.count == 1 ? views[0] : connection.network.readStore(handle) else { return false }
        return Self.holds(connection.storeLinks[store.index], handle)
    }

    private static func holds(_ link: GesNetworkStoreLink, _ handle: GesHandle) -> Bool {
        guard let entry = link.cache[GesStore.entryId(handle)] else { return false }
        return handle.version.isNothing || GesHandleStates.versionEquals(handle.version, entry.handle.version)
    }

    // The view a call reads; nil when the network lists none for its projection.
    private func read(_ connection: GesNetworkConnection, _ call: GesHandleResolveCall) -> GesNetworkStoreLink? {
        let store = views.count == 1 ? views[0] : connection.network.readStore(views[0].type, call.projection)
        return store.map { connection.storeLinks[$0.index] }
    }

    // Answers from the cache what is current: everything once the connection is not connected, a pinned handle the cache
    // holds in exactly its version, an entry of a store that sends state, which came before the message, and a repeated
    // ask whose request was answered. Everything else is requested and answered pending; a request that finds no room in the
    // send queue waits in the unsent identities until it has room, its identities still pending.
    func resolveCurrent(_ batch: GesHandleResolveBatch, waiter: any GesHandleWaiter) throws {
        guard let connection, connection.live else { return try resolveMany(batch) }
        for view in views {
            connection.storeLinks[view.index].misses.removeAll(keepingCapacity: true)
            connection.storeLinks[view.index].missIds.removeAll(keepingCapacity: true)
        }
        for position in 0..<batch.count {
            let call = batch[position]
            guard let link = read(connection, call) else { continue }
            let id = GesNetworkStoreLink.Key(GesStore.entryId(call.handle))
            if link.requested.contains(id) || link.unsentIds.contains(id) || call.isRepeated || Self.holds(link, call.handle) && !call.handle.version.isNothing { continue }
            if link.store.sendsState && !link.forgotten.contains(id) { continue }
            // An accepted subscription keeps the entry current: the owner pushes each change before later messages.
            if !link.subscriptions.isEmpty && !link.forgotten.contains(id) && GesNetworkConnection.subscribed(link, call.handle.withView(.nothing, ""), true) { continue }
            GesNetworkConnection.addMiss(link, call.handle)
        }

        for view in views {
            let link = connection.storeLinks[view.index]
            if !link.misses.isEmpty { _ = connection.requestEntries(view.index, link, false, keepUnsent: true) }
        }
        var awaited: GesNetworkStoreLink?
        for position in 0..<batch.count {
            let call = batch[position]
            guard let link = read(connection, call) else {
                try call.setNotVisible()
                continue
            }
            let id = GesNetworkStoreLink.Key(GesStore.entryId(call.handle))
            if link.requested.contains(id) || link.unsentIds.contains(id) {
                try call.setPending()
                link.awaited.insert(id)
                if awaited === link { continue }
                awaited = link
                if !link.waiters.contains(where: { $0 === waiter }) { link.waiters.append(waiter) }
                continue
            }

            // Current from the cache: a missing entry is missing, not a miss to request.
            link.awaited.remove(id)
            if link.cache[id.text] != nil {
                connection.storeClock += 1
                link.uses[id] = connection.storeClock
            }
            try link.cache.resolve(call)
        }
    }

    private func answer(_ connection: GesNetworkConnection, _ call: GesHandleResolveCall) throws {
        guard let link = read(connection, call) else { return try call.setNotVisible() }
        let id = GesStore.entryId(call.handle)
        if link.cache[id] != nil {
            connection.storeClock += 1
            link.uses[.init(id)] = connection.storeClock
        } else if connection.live {
            GesNetworkConnection.addMiss(link, call.handle)
        }
        try link.cache.resolve(call)
    }

    // A full queue leaves the misses unrequested, so a later read asks again.
    private func request(_ connection: GesNetworkConnection) {
        for view in views {
            let link = connection.storeLinks[view.index]
            if !link.misses.isEmpty { _ = connection.requestEntries(view.index, link, true) }
        }
    }
}
