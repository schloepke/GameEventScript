// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// What a function call sends, sets, cancels and subscribes waits here until it completes (specs/HostRuntime.md#what-a-call-holds).
// Its answers are those the host would have given at once, so each question looks at the held steps first and then at the host.
// The release repeats the steps in their order through the ways of a handler.
struct GesHeldEffects {
    enum Step {
        // An emit or publish that found the queue full is dropped at the release, whatever has room by then.
        case message(GameEventScriptMessage, publish: Bool, isRefused: Bool)
        case send(GameEventScriptMessage, publish: Bool, microseconds: Int64)
        case timer(GameEventScriptMessage, publish: Bool, microseconds: Int64, name: GesValue, repeats: Bool)
        case watch(Watch)
        case cancel(mode: Int, name: GesValue?)
        case subscription(GesSubscriptionTarget, route: (any GesChangeRoute)?, begins: Bool)
        // A block for a type another host owns.
        case change(id: Int64, routed: GesRoutedType, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool)
    }

    struct Watch {
        let message: GameEventScriptMessage
        let publish: Bool
        let condition: GesWatchCondition
        let every: Bool
        let name: GesValue?
        let key: GesHandle?
        let typeName: String
        let boundIndex: Int
    }

    struct Effect {
        let step: Step
        // The places in the queue the step takes more than it frees, and the most that the steps behind it need after it.
        let places: Int
        var placesBehind = 0
    }

    // What a name of the calling instance stands for after the held steps: nothing, or a send that holds places in the queue.
    struct Name {
        var isLive = false
        var places = 0
        // Whether a send that replaces it needs no place of its own.
        var freesPlace = false
    }

    var effects: [Effect] = []
    // The places the held steps take in all, when each is taken in turn.
    var taken = 0
    // The names the call has set or ended; the host's others still stand unless `namesCleared`.
    var names: [GesNamedTimer.Key: Name] = [:]
    var namesCleared = false
    // How many named sends the call adds to those of the host.
    var named = 0
    // The unnamed delayed and deferred sends of the call, and whether it cancelled those the host had.
    var unnamed = 0
    var unnamedPlaces = 0
    var unnamedCleared = false
    var subscriptions: [GesSubscriptionTarget: Bool] = [:]

    mutating func set(_ name: GesNamedTimer.Key, _ old: Name, _ now: Name) {
        named += (now.isLive ? 1 : 0) - (old.isLive ? 1 : 0)
        names[name] = now
    }

    // Gives each held step the places the steps behind it still need, and returns what all need.
    mutating func measurePlaces() -> Int {
        var needed = 0
        for index in effects.indices.reversed() {
            effects[index].placesBehind = needed
            needed = max(0, needed + effects[index].places)
        }
        return needed
    }

    mutating func clear() {
        effects.removeAll(keepingCapacity: true)
        taken = 0
        if !names.isEmpty { names.removeAll(keepingCapacity: true) }
        namesCleared = false
        named = 0
        unnamed = 0
        unnamedPlaces = 0
        unnamedCleared = false
        if !subscriptions.isEmpty { subscriptions.removeAll(keepingCapacity: true) }
    }
}

extension GameEventScriptHost {
    private var isFullForHeld: Bool { !hasRoomForHeld(0) }

    // Whether one more place is free beside those the held steps take and `more`.
    private func hasRoomForHeld(_ more: Int) -> Bool { limits.maxQueuedMessages <= 0 || pendingMessageCount + watchers.count + waitingRepeats + held.taken + more < limits.maxQueuedMessages }

    private func hold(_ step: GesHeldEffects.Step, places: Int = 0) {
        held.taken += places
        if held.taken > heldPlaces { heldPlaces = held.taken }
        held.effects.append(.init(step: step, places: places))
    }

    func holdPublish(_ message: GameEventScriptMessage) -> GesPublishResult {
        .init(localAccepted: holdMessage(message, publish: true), outboundAttempted: false, outboundAccepted: false, outboundDeferred: hasPublishSink)
    }

    // A message nobody receives, or that finds the queue full, is kept too: the release reports it as a handler's.
    func holdMessage(_ message: GameEventScriptMessage, publish: Bool) -> Bool {
        let isReceived = hasRecipient(message)
        let isRefused = isReceived && isFullForHeld
        let isAccepted = isReceived && !isRefused
        hold(.message(message, publish: publish, isRefused: isRefused), places: isAccepted ? 1 : 0)
        return isAccepted
    }

    // A send whose result the function reads.
    func holdSend(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64) throws(GesRuntimeError) -> Bool {
        if microseconds < 0 { return false }
        if microseconds == 0 {
            if isFullForHeld && hasRecipient(message) { return exhausted("MaxQueuedMessages", limits.maxQueuedMessages) }
            if publish { try rejectInternal(message) }
            _ = holdMessage(message, publish: publish)
            return true
        }
        if publish { try rejectInternal(message) }
        let now = elapsedMicroseconds
        if now < 0 || microseconds > Int64.max - now { return false }
        if !publish && !hasRecipient(message) {
            // An emit without a recipient is never queued, but observed.
            hold(.message(message, publish: false, isRefused: false))
            return true
        }
        if isFullForHeld { return exhausted("MaxQueuedMessages", limits.maxQueuedMessages) }
        hold(.send(message, publish: publish, microseconds: microseconds), places: 1)
        held.unnamed += 1
        held.unnamedPlaces += 1
        return true
    }

    private func exhausted(_ name: String, _ limit: Int) -> Bool {
        sendContext.budget.exhaust(name, limit)
        return false
    }

    func holdTimer(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64, name: GesValue, repeats: Bool) -> Bool {
        let key = heldKey(name)
        let old = findName(key)
        if !takesName(old) { return false }
        let isSet = repeats || publish || hasRecipient(message)
        hold(.timer(message, publish: publish, microseconds: microseconds, name: name, repeats: repeats), places: (isSet ? 1 : 0) - old.places)
        held.set(key, old, isSet ? .init(isLive: true, places: 1, freesPlace: true) : .init())
        return true
    }

    // Holds a deferred send that `watch` found valid. It begins to watch when it is released, so changes of the call itself fire it
    // only where the condition holds then.
    func holdWatch(_ message: GameEventScriptMessage, publish: Bool, condition: GesWatchCondition, every: Bool, name: GesValue?, key: GesHandle?, typeName: String, boundIndex: Int, holds: Bool, isEntry: Bool) -> Bool {
        let nameKey = name.map(heldKey)
        let old = nameKey.map(findName) ?? .init()
        if name == nil {
            if isFullForHeld { return exhausted("MaxQueuedMessages", limits.maxQueuedMessages) }
        } else if !takesName(old) {
            return false
        }
        // One whose condition holds already fires at once: its message takes the place, or one more while it goes on watching.
        var watches = !holds || every && !(condition == .removal && isEntry)
        var places = watches ? 1 : 0
        if holds && watches && !hasRoomForHeld(places - old.places) {
            // Without a place for its first firing the send ends, as it does for a handler.
            watches = false
            places = 0
        } else if holds && hasRecipient(message) {
            places += 1
        }
        let watch = GesHeldEffects.Watch(message: message, publish: publish, condition: condition, every: every, name: name, key: key, typeName: typeName, boundIndex: boundIndex)
        hold(.watch(watch), places: places - old.places)
        if let nameKey {
            held.set(nameKey, old, .init(isLive: places > 0, places: places, freesPlace: watches))
        } else if watches {
            // A firing that waits in the queue is out of the reach of a cancel.
            held.unnamed += 1
            held.unnamedPlaces += places
        }
        return true
    }

    private func takesName(_ old: GesHeldEffects.Name) -> Bool {
        if !old.isLive && limits.maxNamedTimers > 0 && namedCount + held.named >= limits.maxNamedTimers { return exhausted("MaxNamedTimers", limits.maxNamedTimers) }
        return old.freesPlace || !isFullForHeld || exhausted("MaxQueuedMessages", limits.maxQueuedMessages)
    }

    private func heldKey(_ name: GesValue) -> GesNamedTimer.Key { .init(instance: call!.instance.registrationID, name: name) }

    private func findName(_ key: GesNamedTimer.Key) -> GesHeldEffects.Name {
        if let known = held.names[key] { return known }
        if held.namesCleared { return .init() }
        return timers[key].map(Self.nameOf) ?? namedWatchers[key].map(Self.nameOf) ?? .init()
    }

    private static func nameOf(_ timer: GesNamedTimer) -> GesHeldEffects.Name {
        let waits = timer.state == .delayed || timer.state == .runnable
        return .init(isLive: true, places: waits ? 1 : 0, freesPlace: waits)
    }

    private static func nameOf(_ watcher: GesWatcher) -> GesHeldEffects.Name { .init(isLive: true, places: places(of: watcher), freesPlace: watcher.watching) }

    private static func places(of watcher: GesWatcher) -> Int { (watcher.watching ? 1 : 0) + watcher.pending.count }

    func holdCancel(mode: Int, name: GesValue?) -> Bool {
        var places = 0
        if mode == 0 {
            guard let key = name.map(heldKey) else { return false }
            let old = findName(key)
            if !old.isLive { return false }
            places = old.places
            held.set(key, old, .init())
        } else {
            var ended = held.names.values.filter(\.isLive)
            let instance = call!.instance!
            if !held.namesCleared {
                for timer in timers.values where timer.instance === instance && held.names[timer.key] == nil { ended.append(Self.nameOf(timer)) }
                for watcher in namedWatchers.values where watcher.instance === instance && held.names[heldKey(watcher.name!)] == nil { ended.append(Self.nameOf(watcher)) }
            }
            var isFound = !ended.isEmpty
            for name in ended { places += name.places }
            held.named -= ended.count
            held.names.removeAll(keepingCapacity: true)
            held.namesCleared = true
            if mode == 2 {
                if held.unnamed > 0 { isFound = true }
                places += held.unnamedPlaces
                if !held.unnamedCleared {
                    for entry in delayed.inOrder where entry.timer == nil && entry.sender === instance {
                        isFound = true
                        places += 1
                    }
                    for watcher in watchers where watcher.name == nil && watcher.instance === instance {
                        isFound = true
                        places += Self.places(of: watcher)
                    }
                }
                held.unnamed = 0
                held.unnamedPlaces = 0
                held.unnamedCleared = true
            }
            if !isFound { return false }
        }
        hold(.cancel(mode: mode, name: name), places: -places)
        return true
    }

    func holdSubscription(_ target: GesSubscriptionTarget, _ route: (any GesChangeRoute)?, subscribe: Bool) throws -> Bool {
        if hasSubscription(target) == subscribe { return subscribe }
        // The route is asked again at the release, so that a refusal has the effects it has for a handler.
        let isTaken = try !subscribe || route == nil || subscriptionCounts[target] != nil || Self.canSubscribe(route!, target)
        hold(.subscription(target, route: route, begins: subscribe))
        if isTaken { held.subscriptions[target] = subscribe }
        return isTaken
    }

    private static func canSubscribe(_ route: any GesChangeRoute, _ target: GesSubscriptionTarget) throws -> Bool {
        do { return try route.canSubscribe(target) } catch let fault as any GesFatalRuntimeError { throw fault } catch { return false }
    }

    // Whether the calling instance holds a target after the held steps.
    private func hasSubscription(_ target: GesSubscriptionTarget) -> Bool { held.subscriptions[target] ?? (instanceSubscriptions[call!.instance.registrationID]?[target] != nil) }

    func holdChange(_ id: Int64, _ routed: GesRoutedType, _ key: GesValue?) { hold(.change(id: id, routed: routed, key: key, operations: storage.operations, overwrite: storage.overwrite)) }

    func releaseHeldEffects() {
        _ = held.measurePlaces()
        held.taken = 0
        for index in held.effects.indices {
            let effect = held.effects[index]
            heldPlaces = effect.placesBehind
            // A refused message meets the limit it met in the function.
            if case .message(_, _, isRefused: true) = effect.step { heldPlaces = limits.maxQueuedMessages }
            do { try release(effect.step) } catch let fault as any GesFatalRuntimeError { record(fault.diagnostic) } catch {}
        }
    }

    private func release(_ step: GesHeldEffects.Step) throws {
        switch step {
        case .message(let message, let publish, _):
            if publish { _ = self.publish(message) } else { _ = emit(message) }
            return
        case .send(let message, let publish, let microseconds):
            _ = try send(message, publish: publish, microseconds: microseconds)
            return
        case .change(let id, let routed, let key, let operations, let overwrite):
            try sendChange(id, routed, key, operations, overwrite: overwrite)
            return
        default: break
        }
        // What belongs to an instance ends with it, also when an extension detached it during the call.
        let instance = call!.instance!
        if !isAttached(instance.registrationID) { return }
        switch step {
        case .timer(let message, let publish, let microseconds, let name, let repeats):
            _ = try sendNamed(message, publish: publish, microseconds: microseconds, name: name, repeats: repeats)
        case .watch(let watch):
            _ = try self.watch(watch.message, publish: watch.publish, condition: watch.condition, every: watch.every, name: watch.name, key: watch.key, typeName: watch.typeName, boundIndex: watch.boundIndex)
        case .cancel(let mode, let name): _ = cancelTimers(mode: mode, name: name)
        case .subscription(let target, let route, let begins): _ = begins ? try subscribe(instance.registrationID, target, route) : try unsubscribe(instance.registrationID, target)
        default: break
        }
    }
}
