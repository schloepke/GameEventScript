// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Host subscription counting and its lifecycle through the embedding API (specs/HostRuntime.md#subscriptions), which the
/// Markdown transport cannot drive: an embedding's refusal, a failed initialization, a reset, the release order and a
/// route's fatal error, and the builder's rules for routes and store listeners, as in the C# tests.
final class SubscriptionTests: XCTestCase {
    private static let schemas = """
        schema :Contact as { label: :Text max 16 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """

    private static let strong = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        projection :Strong of :Contact as { label, strength } where strength > 50
        """

    private static let counter = """
        module main
        on Sub { emit Out(value: subscribe @Target) }
        on Un { emit Out(value: unsubscribe @Target) }
        """

    private static let entries = """
        module main
        on Sub(target as @Target) { subscribe target }
        on Drop(target as @Target) { unsubscribe target }
        """

    private static func schemaSet() throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "targets.gess", text: schemas)]) }

    private static func handleTypes() throws -> [GesHandleType] { try schemaSet().handleTypes }

    private static func store() throws -> GesSubscriptionTarget { try .forStore("Target") }

    func testTheRouteHearsOnlyTheFirstAndTheLastHolder() throws {
        let started = try start(Self.counter, Self.counter)

        try send(started.host, "Sub")
        XCTAssertEqual(started.seen.seen, ["true", "true"])
        XCTAssertEqual(started.route.events, ["subscribe @Target"])

        try send(started.host, "Un")
        XCTAssertEqual(started.route.events, ["subscribe @Target", "unsubscribe @Target"])
    }

    func testDetachReleasesTheInstancesSubscriptions() throws {
        let started = try start(Self.counter, Self.counter)
        try send(started.host, "Sub")

        XCTAssertTrue(started.instances[0].detach())
        XCTAssertEqual(started.route.events, ["subscribe @Target"])
        XCTAssertTrue(started.instances[1].detach())
        XCTAssertEqual(started.route.events, ["subscribe @Target", "unsubscribe @Target"])
    }

    func testARefusalEndsTheTargetHostWideWithoutTellingTheRoute() throws {
        let started = try start(Self.counter, Self.counter)
        try send(started.host, "Sub")

        XCTAssertTrue(started.host.refuseSubscription(try Self.store(), reason: .limit))
        XCTAssertEqual(started.observer.refused, ["@Target limit"])
        XCTAssertEqual(started.route.events, ["subscribe @Target"])
        XCTAssertFalse(started.host.refuseSubscription(try Self.store(), reason: .limit), "The refused target has no holder left.")

        started.seen.seen.removeAll()
        try send(started.host, "Un")
        XCTAssertEqual(started.seen.seen, ["false", "false"])
        XCTAssertEqual(started.route.events, ["subscribe @Target"])

        try send(started.host, "Sub")
        XCTAssertEqual(started.route.events, ["subscribe @Target", "subscribe @Target"])
    }

    func testRefusingAnUnheldTargetOnlyReportsIt() throws {
        let started = try start(Self.counter)

        XCTAssertFalse(started.host.refuseSubscription(try Self.store(), reason: .missing))
        XCTAssertEqual(started.observer.refused, ["@Target missing"])
        XCTAssertEqual(started.route.events, [])
    }

    func testAFailedLaterInitializationReleasesItsSubscriptions() throws {
        let started = try start()
        let instance = try started.host.load(compile("module late\non initialization {\n  subscribe @Target\n  emit Out(value: @Target[:count])\n}"))
        _ = try started.host.runToCompletion()

        XCTAssertEqual(instance.startResult?.state, .runtimeError)
        XCTAssertEqual(started.route.events, ["subscribe @Target", "unsubscribe @Target"])
        XCTAssertFalse(started.host.refuseSubscription(try Self.store(), reason: .limit))
    }

    func testAFailedInitialGroupReleasesEverySubscription() throws {
        let route = Route()
        let host = try build(route, Errors())
        _ = try host.load(compile("module first\non initialization { subscribe @Target }"))
        _ = try host.load(compile("module second\non initialization { emit Out(value: @Target[:count]) }"))

        XCTAssertEqual(try host.start().state, .runtimeError)
        XCTAssertEqual(route.events, ["subscribe @Target", "unsubscribe @Target"])
    }

    func testResetEndsTheSubscriptionsAtTheRoute() throws {
        let started = try start(Self.counter)
        try send(started.host, "Sub")

        try started.host.reset()

        XCTAssertEqual(started.route.events, ["subscribe @Target", "unsubscribe @Target"])
        XCTAssertFalse(started.host.refuseSubscription(try Self.store(), reason: .limit))
    }

    func testDetachAndResetReleaseInSubscriptionOrder() throws {
        for detach in [false, true] {
            let started = try start(Self.entries)
            try send(started.host, "Sub", 3, 1, 2)
            try send(started.host, "Drop", 3)
            try send(started.host, "Sub", 4)
            started.route.events.removeAll()

            if detach { XCTAssertTrue(started.instances[0].detach()) } else { try started.host.reset() }

            XCTAssertEqual(started.route.events, ["unsubscribe @Target:1", "unsubscribe @Target:2", "unsubscribe @Target:4"], detach ? "detach" : "reset")
        }
    }

    // Swift's detach cannot throw: the first fatal error of a route reaches the observer after every target is released,
    // where the C# port throws it from the detach.
    func testDetachReleasesEveryTargetBeforeItReportsTheFirstFatalRouteError() throws {
        let started = try start(Self.entries)
        try send(started.host, "Sub", 3, 1, 2)
        started.route.events.removeAll()
        started.route.fatalOn = true

        XCTAssertTrue(started.instances[0].detach())

        XCTAssertEqual(started.route.events, ["unsubscribe @Target:3", "unsubscribe @Target:1", "unsubscribe @Target:2"])
        XCTAssertEqual(started.observer.codes, ["route.fault"])
    }

    func testTheBuilderKeepsListenersOnOwnedTypesAndRoutesOnOthers() throws {
        let type = try Self.handleTypes()[0]
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withChangeRoute(Route(), for: type).withStoreListener(Listener(), for: "Target"))
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withStoreListener(Listener(), for: "Target").withChangeRoute(Route(), for: type))
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withHandleResolver(Failing(), for: type).withStoreListener(Listener(), for: "Target"))
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withStoreListener(Listener(), for: "Target").withHandleResolver(Failing(), for: type))
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withStoreListener(Listener(), for: "Transaction"))
        // A type takes several listeners, but each one once.
        let listener = Listener()
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withStoreListener(listener, for: "Target").withStoreListener(listener, for: "Target"))
        _ = try GameEventScriptHost.makeBuilder().withStoreListener(listener, for: "Target").withStoreListener(Listener(), for: "Target").build()

        _ = try GameEventScriptHost.makeBuilder().withHandleResolver(Owner(), for: type).withStoreListener(Listener(), for: "Target").build()
        _ = try GameEventScriptHost.makeBuilder().withStoreListener(Listener(), for: "Target").withHandleResolver(Owner(), for: type).build()
        _ = try GameEventScriptHost.makeBuilder().withHandleResolver(Failing(), for: type).withChangeRoute(Route(), for: type).build()
    }

    func testAFailingListenerIsReportedAndTheCommitStands() throws {
        let observer = Errors()
        let listener = Listener(fails: true)
        let host = try GameEventScriptHost.makeBuilder().withStoreListener(listener, for: "Unit").withRuntimeObserver(observer).build()
        _ = try host.load(
            GesProgramBuilder().addScript(
                """
                module main
                record :Unit as { hp: :Number default 50 }
                handle @Unit of :Unit with id :Number integer between 1 and 99
                on Set { transaction { set @Unit(1).hp to 7 } }
                on Read { emit Out(value: @Unit(1).hp) }
                """
            ).compile()
        )
        _ = try host.startForTest()
        let seen = try listen(host)

        try send(host, "Set")
        try send(host, "Read")

        XCTAssertEqual(listener.calls, 1)
        XCTAssertEqual(observer.codes, [GesDiagnosticCodes.runtimeStoreListenerFailure])
        XCTAssertEqual(seen.seen, ["7"])
    }

    func testAFilteredWatchOfACacheFollowsWhatTheCacheApplies() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "strong.gess", text: Self.strong)])
        let types = set.handleTypes
        let cache = Cache()
        cache.held[try target(3)] = contact("Alpha", 20)
        cache.held[try target(4)] = contact("Bravo", 80)
        cache.held[try target(5)] = contact("Gamma", 60)
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(cache, for: types[0]).withChangeRoute(Route(), for: types[0]).build()
        _ = try host.load(
            GesProgramBuilder().importHandles(set, access: .cached).addScript(
                """
                module main
                on Go {
                  let before be emit on creation of @Target(:Strong) Early()
                  subscribe @Target
                  let enter be emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
                  let leave be emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
                  let change be emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
                  emit Out(value: before)
                  emit Out(value: enter and leave and change)
                }
                on Early {}
                on Probe(target as @Target(:Strong)) { emit Out(value: emit on creation of target Out(value: 'born')) }
                on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
                on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
                on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
                """
            ).compile()
        )
        _ = try host.startForTest()
        let seen = try listen(host)

        // Without a covering subscription the watch is not set up; with one it is.
        try send(host, "Go")
        XCTAssertEqual(seen.seen, ["false", "true"])

        // A cached entry watch holds nothing as it is set up: a member's creation waits for a reported one.
        seen.seen.removeAll()
        try send(host, "Probe", 4)
        XCTAssertEqual(seen.seen, ["true"])

        // Entering the view is a creation, a change inside it a change, a removal by the owner leaving it.
        seen.seen.removeAll()
        cache.held[try target(3)] = contact("Alpha", 70)
        cache.held[try target(4)] = contact("Bravo", 90)
        cache.held[try target(5)] = nil
        try host.reportChanges([.init(kind: .changed, handle: target(3)), .init(kind: .changed, handle: target(4)), .init(kind: .removed, handle: target(5))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["enter Alpha", "leave", "change Bravo"])

        // An eviction reports nothing and keeps the membership; a later creation of the evicted entry enters afresh.
        seen.seen.removeAll()
        cache.held[try target(4)] = nil
        try host.reportChanges([])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, [])
        cache.held[try target(3)] = contact("Able", 75)
        try host.reportChanges([.init(kind: .changed, handle: target(3))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["change Able"])
        seen.seen.removeAll()
        cache.held[try target(4)] = contact("Bravo", 95)
        try host.reportChanges([.init(kind: .created, handle: target(4))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["born", "enter Bravo"])

        // Leaving the filter by a change is a removal.
        seen.seen.removeAll()
        cache.held[try target(3)] = contact("Able", 10)
        try host.reportChanges([.init(kind: .changed, handle: target(3))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["leave"])
    }

    func testAnAcceptanceTakesAFilteredCacheWatchsMembershipWithoutFiring() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "strong.gess", text: Self.strong)])
        let types = set.handleTypes
        let cache = Cache()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(cache, for: types[0]).withChangeRoute(Route(), for: types[0]).build()
        _ = try host.load(
            GesProgramBuilder().importHandles(set, access: .cached).addScript(
                """
                module main
                on Go {
                  subscribe @Target
                  emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
                  emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
                  emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
                }
                on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
                on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
                on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
                """
            ).compile()
        )
        _ = try host.startForTest()
        let seen = try listen(host)
        try send(host, "Go")

        // The initial state fills the cache unreported; the acceptance takes the members from it and fires nothing.
        cache.held[try target(4)] = contact("Bravo", 80)
        cache.held[try target(5)] = contact("Gamma", 60)
        XCTAssertTrue(host.acceptSubscription(try Self.store()))
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, [])

        cache.held[try target(4)] = contact("Bravo", 90)
        cache.held[try target(5)] = nil
        try host.reportChanges([.init(kind: .changed, handle: target(4)), .init(kind: .removed, handle: target(5))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["leave", "change Bravo"])

        XCTAssertFalse(host.acceptSubscription(try .forHandle(target(9), root: false)), "No instance holds the entry target.")
        XCTAssertFalse(try GameEventScriptHost.makeBuilder().build().acceptSubscription(try Self.store()), "A type without a route is not accepted.")
    }

    // An acceptance runs outside any handler, so a failing listing or an entry that does not fit the view reaches the
    // observer instead of escaping the pump, and the entry does not become a member.
    func testAFaultWhileAnAcceptanceTakesTheMembershipReachesTheObserver() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "strong.gess", text: Self.strong)])
        let types = set.handleTypes
        let cache = Cache()
        let observer = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(cache, for: types[0]).withChangeRoute(Route(), for: types[0]).withRuntimeObserver(observer).build()
        _ = try host.load(
            GesProgramBuilder().importHandles(set, access: .cached).addScript(
                """
                module main
                on Go {
                  subscribe @Target
                  emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
                }
                on Entered(target as @Target(:Strong)) { emit Out(value: 'enter') }
                """
            ).compile()
        )
        _ = try host.startForTest()
        let seen = try listen(host)
        try send(host, "Go")

        cache.held[try target(4)] = contact("Bravo", 80)
        cache.listingFails = true
        XCTAssertTrue(host.acceptSubscription(try Self.store()))
        _ = try host.runToCompletion()
        XCTAssertEqual(observer.codes, ["runtime.handleResolveFailed"])

        cache.listingFails = false
        cache.held[try target(4)] = contact("Bravo", 500)
        XCTAssertTrue(host.acceptSubscription(try Self.store()))
        _ = try host.runToCompletion()
        XCTAssertEqual(observer.codes, ["runtime.handleResolveFailed", "runtime.invalidHandleState"])
        XCTAssertEqual(seen.seen, [])

        // Neither acceptance made the entry a member, so its reported change into the view enters it.
        cache.held[try target(4)] = contact("Bravo", 80)
        try host.reportChanges([.init(kind: .changed, handle: target(4))])
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, ["enter"])
    }

    private func target(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Target", id: .integer(id)) }

    private func contact(_ label: String, _ strength: Int64) -> GesValue { .record(typeName: "Contact", [("label", .text(label)), ("strength", .integer(strength))]) }

    private struct Started {
        let host: GameEventScriptHost
        let route: Route
        let observer: Errors
        let instances: [GesProgramInstance]
        let seen: SeenHandler
    }

    private func start(_ scripts: String...) throws -> Started {
        let route = Route()
        let observer = Errors()
        let host = try build(route, observer)
        let instances = try scripts.map { try host.load(compile($0)) }
        _ = try host.startForTest()
        return Started(host: host, route: route, observer: observer, instances: instances, seen: try listen(host))
    }

    private func build(_ route: Route, _ observer: Errors) throws -> GameEventScriptHost {
        let type = try Self.handleTypes()[0]
        return try GameEventScriptHost.makeBuilder().withHandleResolver(Failing(), for: type).withChangeRoute(route, for: type).withRuntimeObserver(observer).build()
    }

    private func compile(_ script: String) throws -> GameEventScriptProgram {
        try GesProgramBuilder().importHandles(Self.schemaSet(), access: .cached).addScript(script).compile()
    }

    private func listen(_ host: GameEventScriptHost) throws -> SeenHandler {
        let seen = SeenHandler()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        return seen
    }

    private func send(_ host: GameEventScriptHost, _ name: String) throws {
        XCTAssertTrue(try host.receive(.init(name: name)))
        _ = try host.runToCompletion()
    }

    private func send(_ host: GameEventScriptHost, _ name: String, _ targets: Int64...) throws {
        for id in targets {
            let handle = try GesHandle(typeName: "Target", id: .integer(id))
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: name, arguments: [.init(name: "target", value: .handle(handle))])))
            _ = try host.runToCompletion()
        }
    }

    private struct Offline: Error {}

    private final class Route: GesChangeRoute {
        var events: [String] = []
        var fatalOn = false

        func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws { throw Offline() }

        func compensate(_ transactionId: Int64, typeName: String) throws { throw Offline() }

        func subscribe(_ target: GesSubscriptionTarget) throws -> Bool {
            events.append("subscribe \(target)")
            return true
        }

        func unsubscribe(_ target: GesSubscriptionTarget) throws {
            events.append("unsubscribe \(target)")
            if fatalOn { throw try GesExtensionFaultError(code: "route.fault", message: "The route fails.") }
        }

        func subscribesStore(_ typeName: String, projection: String) throws -> Bool { false }
    }

    // A network cache that cannot reach the owner: every read fails the reading handler.
    private final class Failing: GesHandleResolver {
        var authority: GesHandleAuthority { .cache }

        func resolve(_ call: GesHandleResolveCall) throws { throw Offline() }

        func handles(root: GesHandle?) throws -> [GesHandle]? { throw Offline() }
    }

    // A network cache: it answers only the entries it holds, whatever view a read names, and lists them.
    private final class Cache: GesHandleResolver {
        var held: [GesHandle: GesValue] = [:]

        var authority: GesHandleAuthority { .cache }

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = held[try GesHandle(typeName: "Target", id: call.handle.id)] {
                try call.setState(state)
            } else {
                try call.setMissing()
            }
        }

        func contains(_ handle: GesHandle) throws -> Bool? { held[try GesHandle(typeName: "Target", id: handle.id)] != nil }

        var listingFails = false

        func handles(root: GesHandle?) throws -> [GesHandle]? {
            if listingFails { throw Offline() }
            return held.keys.sorted()
        }
    }

    private final class Owner: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }
    }

    private final class Listener: GesStoreListener {
        let fails: Bool
        private(set) var calls = 0

        init(fails: Bool = false) { self.fails = fails }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
            calls += 1
            if fails { throw Offline() }
        }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []
        var refused: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }

        func subscriptionRefused(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) { refused.append("\(target) \(reason)") }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
