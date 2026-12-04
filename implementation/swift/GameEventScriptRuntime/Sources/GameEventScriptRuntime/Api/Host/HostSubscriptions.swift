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
        guard let type = owned?.type ?? storage.routed(name)?.type else { return false }
        if root {
            guard type.part != nil, let rootType = type.root, handle!.typeName == rootType.name else { return false }
        }
        // The owner's own store is always current: subscribing to it does nothing.
        if owned != nil { return true }
        let routed = storage.routed(name)!
        let target: GesSubscriptionTarget =
            if let handle {
                root
                    ? .make(GesHandle.fromWire(typeName: name, id: handle.id, version: .nothing, part: .nothing, isKeyed: type.isKeyed), root: true)
                    : .make(handle, root: type.part != nil && !handle.hasPart)
            } else {
                .store(name)
            }
        return subscribe ? try self.subscribe(instance.registrationID, target, routed.route) : try unsubscribe(instance.registrationID, target)
    }

    private func subscribe(_ instance: Int64, _ target: GesSubscriptionTarget, _ route: any GesChangeRoute) throws -> Bool {
        if instanceSubscriptions[instance]?.contains(target) == true { return true }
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
        instanceSubscriptions[instance, default: []].insert(target)
        return true
    }

    private func unsubscribe(_ instance: Int64, _ target: GesSubscriptionTarget) throws -> Bool {
        guard instanceSubscriptions[instance]?.remove(target) != nil else { return false }
        if instanceSubscriptions[instance]!.isEmpty { instanceSubscriptions[instance] = nil }
        try release(target)
        return true
    }

    // Counts one holder less and ends the target at the route when none is left.
    private func release(_ target: GesSubscriptionTarget) throws {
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

    // A reset ends every subscription at its route.
    func clearSubscriptions() throws {
        instanceSubscriptions.removeAll()
        if subscriptionCounts.isEmpty { return }
        let ended = subscriptionCounts
        subscriptionCounts.removeAll()
        for (target, entry) in ended { try Self.endAtRoute(entry.route, target) }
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
