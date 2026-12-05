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
        if instanceSubscriptions[instance]?.contains(target) == true { return true }
        if let route {
            var count = 0
            var holder = route
            if let entry = subscriptionCounts[target] {
                count = entry.count
                holder = entry.route
            } else {
                let accepted: Bool
                do { accepted = try route.subscribe(target) } catch let fault as any GesFatalRuntimeError { throw fault } catch { accepted = false }
                if !accepted { return false }
            }
            subscriptionCounts[target] = (holder, count + 1)
        } else {
            holdOwned(target)
        }
        instanceSubscriptions[instance, default: []].insert(target)
        return true
    }

    /// Ends a subscription the owner or the cache refused (specs/HostRuntime.md#subscriptions): every instance of this host
    /// gives it up, its count becomes 0 and the observer hears `GesRuntimeObserver.subscriptionRefused(_:reason:)`; the
    /// change route does not hear an unsubscription. A network connection reports its refusals through its events, and the
    /// embedding passes them here.
    ///
    /// - Parameters:
    ///   - target: The refused target.
    ///   - reason: Why it was refused.
    /// - Returns: Whether the host held the target at a change route.
    @discardableResult
    public func refuseSubscription(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) -> Bool {
        guard subscriptionCounts.removeValue(forKey: target) != nil else { return false }
        if !instanceSubscriptions.isEmpty {
            var emptied: [Int64] = []
            for (instance, var targets) in instanceSubscriptions where targets.remove(target) != nil {
                if targets.isEmpty { emptied.append(instance) } else { instanceSubscriptions[instance] = targets }
            }
            for instance in emptied { instanceSubscriptions[instance] = nil }
        }
        observer?.subscriptionRefused(target, reason: reason)
        return true
    }

    /// Counts one holder more of a target of a store the host owns; the first tells the store's native source that its
    /// watches changed. Network connections hold their subscribers' targets here as well.
    ///
    /// - Parameter target: The target a subscriber holds.
    @_spi(Network)
    public func holdOwned(_ target: GesSubscriptionTarget) {
        let count = ownedSubscriptions[target] ?? 0
        ownedSubscriptions[target] = count + 1
        guard count == 0, let store = storage.store(target.typeName) else { return }
        store.subscriptions += 1
        notifyWatches(store)
    }

    /// Counts one holder less of a target of a store the host owns; the last tells the store's native source.
    ///
    /// - Parameter target: The target a subscriber gave up.
    @_spi(Network)
    public func releaseOwned(_ target: GesSubscriptionTarget) {
        guard let count = ownedSubscriptions[target] else { return }
        if count > 1 {
            ownedSubscriptions[target] = count - 1
            return
        }
        ownedSubscriptions[target] = nil
        guard let store = storage.store(target.typeName), store.subscriptions > 0 else { return }
        store.subscriptions -= 1
        notifyWatches(store)
    }

    private func unsubscribe(_ instance: Int64, _ target: GesSubscriptionTarget) throws -> Bool {
        guard instanceSubscriptions[instance]?.remove(target) != nil else { return false }
        if instanceSubscriptions[instance]!.isEmpty { instanceSubscriptions[instance] = nil }
        try release(target)
        return true
    }

    // Counts one holder less and ends the target at the route when none is left.
    private func release(_ target: GesSubscriptionTarget) throws {
        if ownedSubscriptions[target] != nil {
            releaseOwned(target)
            return
        }
        let entry = subscriptionCounts[target]!
        if entry.count > 1 {
            subscriptionCounts[target] = (entry.route, entry.count - 1)
            return
        }
        subscriptionCounts[target] = nil
        try Self.endAtRoute(entry.route, target)
    }

    private static func endAtRoute(_ route: any GesChangeRoute, _ target: GesSubscriptionTarget) throws {
        do { try route.unsubscribe(target) } catch let fault as any GesFatalRuntimeError { throw fault } catch {}
    }

    // A detached or failed instance gives up its subscriptions; a detach cannot fail, so a route's fault is dropped too.
    func detachSubscriptions(_ instance: GesProgramInstance) {
        guard let targets = instanceSubscriptions.removeValue(forKey: instance.registrationID) else { return }
        for target in targets { try? release(target) }
    }

    // A reset ends every subscription at its route and tells the native sources of owned stores that nothing is subscribed.
    func clearSubscriptions() throws {
        instanceSubscriptions.removeAll()
        if !ownedSubscriptions.isEmpty {
            let targets = Array(ownedSubscriptions.keys)
            ownedSubscriptions.removeAll()
            for target in targets {
                guard let store = storage.store(target.typeName), store.subscriptions > 0 else { continue }
                store.subscriptions = 0
                notifyWatches(store)
            }
        }
        if subscriptionCounts.isEmpty { return }
        let ended = subscriptionCounts
        subscriptionCounts.removeAll()
        for (target, entry) in ended { try Self.endAtRoute(entry.route, target) }
    }

    // Whether the route keeps the whole store of a cached type current on its own (a static subscription of a network); a
    // failing route counts as false.
    static func routeSubscribesStore(_ route: any GesChangeRoute, _ typeName: String) throws(GesRuntimeError) -> Bool {
        do { return try route.subscribesStore(typeName) } catch let fault as any GesFatalRuntimeError { throw GesRuntimeError(diagnostic: fault.diagnostic) } catch { return false }
    }

    // Whether a subscription the host holds covers a watch of a cached type: a store subscription covers everything, a root
    // subscription the root's parts and entries, an entry subscription the entry.
    func subscriptionCovers(_ typeName: String, _ mode: GesWatchMode, _ key: GesHandle?) -> Bool {
        if subscriptionCounts.isEmpty { return false }
        for target in subscriptionCounts.keys where target.typeName == typeName {
            if target.kind == .store { return true }
            if mode == .store { continue }
            if target.kind == .root ? GesHandle.keyEquals(target.handle!.id, key!.id) : mode == .entry && target.handle! == key! { return true }
        }
        return false
    }
}
