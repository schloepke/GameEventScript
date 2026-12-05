// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Subscriptions to the stores other hosts own (specs/HostRuntime.md#subscriptions): the targets each instance holds and the
// host-wide count per target, of which the route hears only 0→1 and 1→0.
extension GameEventScriptHost {
    // Runs a `subscribe` or `unsubscribe` of the running instance: a store target has no handle, an entry target names its
    // handle, and a root target (`@X(root)`) names the type and the root's handle.
    func subscribeFromContext(typeName: String, handle: GesHandle?, root: Bool, subscribe: Bool) throws -> Bool {
        guard !random.hasActiveScopeFault, let instance = activeHandler?.instance else { return false }
        let name = root ? typeName : handle?.typeName ?? typeName
        let owned = storage.store(name)
        let routed = owned == nil ? storage.routed(name) : nil
        guard let type = owned?.type ?? routed?.type else { return false }
        if root {
            guard type.part != nil, let rootType = type.root, handle!.typeName == rootType.name else { return false }
        }
        let target: GesSubscriptionTarget =
            if let handle {
                root
                    ? .make(GesHandle.fromWire(typeName: name, id: handle.id, version: .nothing, part: .nothing, isKeyed: type.isKeyed), root: true)
                    : .make(handle, root: type.part != nil && !handle.hasPart)
            } else {
                .store(name)
            }
        return subscribe ? try self.subscribe(instance.registrationID, target, routed?.route) : try unsubscribe(instance.registrationID, target)
    }

    // Holds a target for an instance; a target of a store the host owns has no route and is always accepted.
    private func subscribe(_ instance: Int64, _ target: GesSubscriptionTarget, _ route: (any GesChangeRoute)?) throws -> Bool {
        if instanceSubscriptions[instance]?[target] != nil { return true }
        if let route {
            if let entry = subscriptionCounts[target] {
                subscriptionCounts[target] = (entry.route, entry.count + 1, entry.order)
            } else {
                let accepted: Bool
                do { accepted = try route.subscribe(target) } catch let fault as any GesFatalRuntimeError { throw fault } catch { accepted = false }
                if !accepted { return false }
                subscriptionSequence += 1
                subscriptionCounts[target] = (route, 1, subscriptionSequence)
                subscriptionTypes[target.typeName, default: []].append(target)
            }
        } else {
            hold(target, connection: false)
        }
        subscriptionSequence += 1
        instanceSubscriptions[instance, default: [:]][target] = subscriptionSequence
        return true
    }

    /// Ends a subscription the owner or the cache refused (specs/HostRuntime.md#subscriptions): every instance of this host
    /// gives it up, its count becomes 0 and the observer hears `GesRuntimeObserver.subscriptionRefused(_:reason:)`; the
    /// change route does not hear an unsubscription. A network connection ends its refusals in its receiving host itself
    /// (`GesNetworkConnection.receivingHost`); its event only informs the embedding, which does not pass it on.
    ///
    /// The observer also hears a refusal of a target no instance holds, such as a network's static subscription, when this
    /// host routes the target's type.
    ///
    /// - Parameters:
    ///   - target: The refused target.
    ///   - reason: Why it was refused.
    /// - Returns: Whether the host held the target at a change route.
    @discardableResult
    public func refuseSubscription(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) -> Bool {
        guard subscriptionCounts.removeValue(forKey: target) != nil else {
            if storage.routed(target.typeName) != nil { observer?.subscriptionRefused(target, reason: reason) }
            return false
        }
        unindex(target)
        if !instanceSubscriptions.isEmpty {
            var emptied: [Int64] = []
            for (instance, var targets) in instanceSubscriptions where targets.removeValue(forKey: target) != nil {
                if targets.isEmpty { emptied.append(instance) } else { instanceSubscriptions[instance] = targets }
            }
            for instance in emptied { instanceSubscriptions[instance] = nil }
        }
        observer?.subscriptionRefused(target, reason: reason)
        return true
    }

    /// Reports that the owner accepted a subscription after its initial state arrived (specs/HostRuntime.md#subscriptions):
    /// when the next pump starts, after the changes reported before, the filtered watches of the cached type that the target
    /// covers take their membership from what the cache then holds, without firing. A network connection reports its
    /// accepted answers to its receiving host itself, in order with its events (`GesNetworkConnection.receivingHost`).
    ///
    /// - Parameter target: The accepted target.
    /// - Returns: Whether the host held the target at a change route.
    @discardableResult
    public func acceptSubscription(_ target: GesSubscriptionTarget) -> Bool {
        guard storage.routed(target.typeName) != nil else { return false }
        queueAcceptance(target)
        return subscriptionCounts[target] != nil
    }

    /// Counts one network connection more that holds a target of a store the host owns for its subscriber; the first holder
    /// tells the store's native source that its watches changed, and a reset keeps the hold.
    ///
    /// - Parameter target: The target a subscriber holds.
    @_spi(Network)
    public func holdOwned(_ target: GesSubscriptionTarget) { hold(target, connection: true) }

    /// Counts one network connection less that holds a target of a store the host owns; the last holder tells the store's
    /// native source.
    ///
    /// - Parameter target: The target a subscriber gave up.
    @_spi(Network)
    public func releaseOwned(_ target: GesSubscriptionTarget) { releaseHold(target, connection: true) }

    // Counts one holder more of a target of a store the host owns; the first tells the store's native source that its
    // watches changed.
    private func hold(_ target: GesSubscriptionTarget, connection: Bool) {
        let found = ownedSubscriptions[target]
        var entry = found ?? (0, 0, 0)
        if found == nil {
            subscriptionSequence += 1
            entry.order = subscriptionSequence
        }
        if connection { entry.connections += 1 } else { entry.instances += 1 }
        ownedSubscriptions[target] = entry
        guard found == nil, let store = storage.store(target.typeName) else { return }
        store.subscriptions += 1
        notifyWatches(store)
    }

    // Counts one holder less of a target of a store the host owns; the last tells the store's native source.
    private func releaseHold(_ target: GesSubscriptionTarget, connection: Bool) {
        guard var entry = ownedSubscriptions[target], (connection ? entry.connections : entry.instances) > 0 else { return }
        if connection { entry.connections -= 1 } else { entry.instances -= 1 }
        if entry.instances + entry.connections > 0 {
            ownedSubscriptions[target] = entry
            return
        }
        ownedSubscriptions[target] = nil
        guard let store = storage.store(target.typeName), store.subscriptions > 0 else { return }
        store.subscriptions -= 1
        notifyWatches(store)
    }

    private func unsubscribe(_ instance: Int64, _ target: GesSubscriptionTarget) throws -> Bool {
        guard instanceSubscriptions[instance]?.removeValue(forKey: target) != nil else { return false }
        if instanceSubscriptions[instance]!.isEmpty { instanceSubscriptions[instance] = nil }
        try release(target)
        return true
    }

    // Counts one instance less and ends the target at the route when none is left.
    private func release(_ target: GesSubscriptionTarget) throws {
        guard let entry = subscriptionCounts[target] else {
            releaseHold(target, connection: false)
            return
        }
        if entry.count > 1 {
            subscriptionCounts[target] = (entry.route, entry.count - 1, entry.order)
            return
        }
        subscriptionCounts[target] = nil
        unindex(target)
        try Self.endAtRoute(entry.route, target)
    }

    private func unindex(_ target: GesSubscriptionTarget) {
        guard var typed = subscriptionTypes[target.typeName], let index = typed.firstIndex(of: target) else { return }
        typed.remove(at: index)
        subscriptionTypes[target.typeName] = typed.isEmpty ? nil : typed
    }

    private static func endAtRoute(_ route: any GesChangeRoute, _ target: GesSubscriptionTarget) throws {
        do { try route.unsubscribe(target) } catch let fault as any GesFatalRuntimeError { throw fault } catch {}
    }

    // A detached or failed instance gives up its subscriptions in the order it subscribed them; every one is released. A
    // detach cannot throw, so the first fatal error of a route ends the running handler, as a native source's does
    // (`notifyWatches(_:)`), or reaches the observer; the C# port throws it from the detach.
    func detachSubscriptions(_ instance: GesProgramInstance) {
        guard let held = instanceSubscriptions.removeValue(forKey: instance.registrationID) else { return }
        var fault: (any GesFatalRuntimeError)?
        for (target, _) in held.sorted(by: { $0.value < $1.value }) {
            do { try release(target) } catch let error as any GesFatalRuntimeError {
                if fault == nil { fault = error }
            } catch {}
        }
        guard let fault else { return }
        if activeHandler != nil {
            if pendingFault == nil { pendingFault = GesRuntimeError(diagnostic: fault.diagnostic) }
        } else {
            observer?.runtimeError(fault.diagnostic)
        }
    }

    // A reset ends the instances' subscriptions in the order they began: holds of owned stores that no network connection
    // keeps end first, each affected native source hearing once, then the targets at their routes. Every one is released,
    // and the first fatal error is thrown afterwards.
    func clearSubscriptions() throws {
        instanceSubscriptions.removeAll()
        if !ownedSubscriptions.isEmpty {
            var changed: [GesInternalStore] = []
            for (target, entry) in ownedSubscriptions.sorted(by: { $0.value.order < $1.value.order }) where entry.instances > 0 {
                if entry.connections > 0 {
                    ownedSubscriptions[target] = (0, entry.connections, entry.order)
                    continue
                }
                ownedSubscriptions[target] = nil
                guard let store = storage.store(target.typeName), store.subscriptions > 0 else { continue }
                store.subscriptions -= 1
                if !changed.contains(where: { $0 === store }) { changed.append(store) }
            }
            for store in changed { notifyWatches(store) }
        }
        if subscriptionCounts.isEmpty { return }
        let ended = subscriptionCounts.sorted { $0.value.order < $1.value.order }
        subscriptionCounts.removeAll()
        subscriptionTypes.removeAll()
        var fault: (any Error)?
        for (target, entry) in ended {
            do { try Self.endAtRoute(entry.route, target) } catch { if fault == nil { fault = error } }
        }
        if let fault { throw fault }
    }

    // Whether the route keeps the whole store of a cached type current on its own (a static subscription of a network); a
    // failing route counts as false.
    static func routeSubscribesStore(_ route: any GesChangeRoute, _ typeName: String) throws(GesRuntimeError) -> Bool {
        do { return try route.subscribesStore(typeName) } catch let fault as any GesFatalRuntimeError { throw GesRuntimeError(diagnostic: fault.diagnostic) } catch { return false }
    }

    // Whether a subscription the host holds covers a watch of a cached type: a store subscription covers everything, a root
    // subscription the root's parts and entries, an entry subscription the entry.
    func subscriptionCovers(_ typeName: String, _ mode: GesWatchMode, _ key: GesHandle?) -> Bool {
        guard let targets = subscriptionTypes[typeName] else { return false }
        for target in targets {
            if target.kind == .store { return true }
            if mode == .store { continue }
            if target.kind == .root ? GesHandle.keyEquals(target.handle!.id, key!.id) : mode == .entry && target.handle! == key! { return true }
        }
        return false
    }

    // Whether a target covers one entry: a store target every entry, a root target the root's parts and entries, an entry
    // target the entry.
    static func covers(_ target: GesSubscriptionTarget, _ key: GesHandle) -> Bool {
        switch target.kind {
        case .store: true
        case .root: GesHandle.keyEquals(target.handle!.id, key.id)
        case .entry: target.handle! == key
        }
    }
}
