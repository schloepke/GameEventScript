// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

/// A receiving connection reports an accepted subscription to its receiving host only once the embedding has taken the
/// events received before it, and drops it when the subscription ended in the meantime (specs/Network.md#store-subscriptions);
/// the Markdown network transport has no script host to observe the filtered watches. Mirrors the C# tests.
final class NetworkAcceptanceTests: XCTestCase {
    private static let source = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, twice: :Number computed by strength * 2 }
        projection :Strong of :Contact as { label, strength } where strength > 50
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Target
        }
        """

    private static let script = """
        module main
        on Go {
          subscribe @Target
          emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
          emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
          emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
        }
        on One(target as @Target) { subscribe target }
        on Watch(target as @Target(:Strong)) { emit on every removal of target named 'gone' Out(value: 'gone') }
        on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
        on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
        on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
        on Probe(target as @Target) { emit Out(value: 'twice ' + (target.twice as :Text)) }
        """

    private static let views = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        projection :Named of :Contact as { label }
        projection :Short of :Named as { label }
        projection :Strong of :Contact as { label, strength } where strength > 50
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Target {
            as :Named accepting changes from client
            as :Strong
          }
          client subscribes @Target(:Strong)
        }
        """

    private static let viewScript = """
        module main
        on Go {
          let early be emit on change of @Target(:Named) Changed(target: nothing)
          let strong be emit on every change of @Target(:Strong) as entry named 'strong' StrongChanged(target: entry)
          let left be emit on every removal of @Target(:Strong) as entry named 'left' Left(target: entry)
          let named be subscribe @Target(:Named)
          let unlisted be subscribe @Target(:Short)
          let unnamed be subscribe @Target
          let short be emit on every change of @Target(:Short) as entry named 'short' Changed(target: entry)
          emit Out(value: [early, strong, left, named, unlisted, unnamed, short] as :Text)
        }
        on Count { emit Out(value: [@Target(:Named)[:count], @Target(:Short)[:count], @Target(:Strong)[:count], @Target[:count] default -1] as :Text) }
        on Changed(target as @Target(:Short)) { emit Out(value: 'short ' + target.label) }
        on StrongChanged(target as @Target(:Strong)) { emit Out(value: 'strong ' + (target.strength as :Text)) }
        on Left(target) { emit Out(value: 'left') }
        on Rename(target as @Target(:Named)) { transaction { set target.label to 'Omega' } }
        on Shorten(target as @Target(:Short)) {
          let t be transaction { set target.label to 'Omega' }
          emit Out(value: t.reason as :Text)
        }
        """

    // Two views of one type on one script host (specs/HostRuntime.md#several-views): each is subscribed, watched, listed and
    // changed for itself, :Strong by the network's static subscription. A handle through :Short, which is not listed, reads
    // :Named, but neither subscribes nor changes through it.
    func testScriptsOfAClientHostReadSubscribeAndChangeEachView() throws {
        let started = try start(Self.views, Self.viewScript, access: .acceptsChanges)
        var now: Int64 = 0
        try send(started.host, "Go")
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen, ["refused @Target(:Short) notShared", "refused @Target notShared", "[false, true, true, true, false, false, true]"])
        started.seen.seen.removeAll()
        try send(started.host, "Count")
        XCTAssertEqual(started.seen.seen, ["[2, 2, 2, -1]"])
        started.seen.seen.removeAll()

        // A change that only :Strong shows, then one that takes the entry out of :Strong and renames it in :Named.
        started.objects.states[try target(4)] = contact("Beta", 90)
        try started.loop.server.storeListener.storeChanged("Target", created: [], changed: [try target(4)], removed: [])
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        started.objects.states[try target(5)] = contact("Delta", 10)
        try started.loop.server.storeListener.storeChanged("Target", created: [], changed: [try target(5)], removed: [])
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen.sorted(), ["left", "short Delta", "strong 90"])
        started.seen.seen.removeAll()
        try send(started.host, "Count")
        XCTAssertEqual(started.seen.seen, ["[2, 2, 1, -1]"])
        started.seen.seen.removeAll()

        try send(started.host, "Rename", 5)
        try send(started.host, "Shorten", 5)
        XCTAssertEqual(started.seen.seen, ["#unreachable"])
        try settle(started.loop, &now)
        var requests: [GesChangeRequest] = []
        var next = started.loop.server.nextEvent()
        while next.kind != .none {
            if next.kind == .changeRequested, let request = next.changeRequest { requests.append(request) }
            next = started.loop.server.nextEvent()
        }
        XCTAssertEqual(requests.count, 1)
        XCTAssertEqual(requests.first?.operations.first?.projection, "Named")
        XCTAssertEqual(requests.first?.operations.first?.field, "label")
    }

    func testAnAcceptanceWaitsBehindTheEventsReceivedBeforeIt() throws {
        let started = try start()
        var now: Int64 = 0
        try send(started.host, "Go")
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        try send(started.host, "Watch", 5)
        XCTAssertEqual(started.seen.seen, [], "The acceptance takes the initial state's members without firing.")

        // The owner moves the watched entry out of the filter, then an entry subscription of it arrives: the receiver gets
        // the push, the initial state and the accepted answer before the embedding takes the push's event. Taking the
        // entry watch's membership from the cache, which already holds the new state, before the change is reported
        // would swallow its leaving.
        started.objects.states[try target(5)] = contact("Gamma", 10)
        try started.loop.server.storeListener.storeChanged("Target", created: [], changed: [try target(5)], removed: [])
        try settle(started.loop, &now)
        try send(started.host, "One", 5)
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen.sorted(), ["gone", "leave"])
    }

    // The cache keeps an entry's stored fields, so that its answer checks like the owner's, and the receiving host adds the
    // computed fields (specs/HostRuntime.md#handles).
    func testAComputedFieldReadsThroughTheCache() throws {
        let started = try start()
        var now: Int64 = 0
        try send(started.host, "Go")
        try settle(started.loop, &now)
        try take(started.loop, started.host, &now)
        try send(started.host, "Probe", 4)
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen, ["twice 160"])
    }

    func testAnAcceptanceOfASubscriptionEndedMeanwhileIsDropped() throws {
        let started = try start()
        var now: Int64 = 0

        // The accepted answer waits behind its initial state when the embedding ends the subscription at the route.
        try send(started.host, "Go")
        try settle(started.loop, &now)
        try started.loop.client.changeRoute.unsubscribe(.forStore("Target"))
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen, [])

        // Without the acceptance the filtered view has no members, so the reported entry enters it.
        try started.host.reportChanges([GesHandleChange(kind: .changed, handle: try target(4))])
        try take(started.loop, started.host, &now)
        XCTAssertEqual(started.seen.seen, ["enter Beta"])
    }

    private struct Started {
        let loop: GesNetworkSimulator
        let host: GameEventScriptHost
        let seen: SeenHandler
        let objects: Objects
    }

    private func start(_ source: String = NetworkAcceptanceTests.source, _ script: String = NetworkAcceptanceTests.script, access: GesHandleAccess = .cached) throws -> Started {
        let set = try GesSchemaSet(parsing: source)
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Target" })
        let loop = try connected(set.network("Game").bind())
        let objects = Objects()
        objects.states[try target(4)] = contact("Beta", 80)
        objects.states[try target(5)] = contact("Gamma", 60)
        try loop.server.own(type, resolver: objects, party: 1)

        let seen = SeenHandler()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(loop.client.resolver(type), for: type).withChangeRoute(loop.client.changeRoute, for: type)
            .withRuntimeObserver(Errors(seen)).build()
        _ = try host.load(GesProgramBuilder().withHandleTypes(set.handleTypes, access: access).addScript(script).compile())
        _ = try host.startForTest()
        loop.client.receivingHost = host
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        return Started(loop: loop, host: host, seen: seen, objects: objects)
    }

    private func connected(_ network: GesBoundNetwork) throws -> GesNetworkSimulator {
        var options = GesNetworkOptions()
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: options)
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: options)
        let loop = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 1000, jitterMicroseconds: 0, lossPerMille: 0)
        var now: Int64 = 0
        while server.state != .awaitAccept && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(server.nextEvent().kind, .connecting)
        try server.accept()
        while client.state != .connected && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(client.nextEvent().kind, .connected)
        XCTAssertEqual(server.nextEvent().kind, .connected)
        return loop
    }

    private func settle(_ loop: GesNetworkSimulator, _ now: inout Int64) throws {
        for _ in 0..<400 {
            now += 10_000
            try loop.advance(now)
        }
    }

    // The embedding pumps, then takes the connection's events in order, reports each store update's changes and pumps
    // again, until a paused read has its answer.
    private func take(_ loop: GesNetworkSimulator, _ host: GameEventScriptHost, _ now: inout Int64) throws {
        for _ in 0..<4 {
            _ = try host.runToCompletion()
            var next = loop.client.nextEvent()
            while next.kind != .none {
                XCTAssertNotEqual(next.kind, .closed)
                if next.kind == .storeUpdated { try host.reportChanges(next.changes) }
                next = loop.client.nextEvent()
            }

            _ = try host.runToCompletion()
            try settle(loop, &now)
        }
    }

    private func send(_ host: GameEventScriptHost, _ name: String, _ targets: Int64...) throws {
        let arguments = try targets.map { try GesMessageArgument(name: "target", value: .handle(try target($0))) }
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: name, arguments: arguments)))
        _ = try host.runToCompletion()
    }

    private func target(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Target", id: .integer(id)) }

    private func contact(_ label: String, _ strength: Int64) -> GesValue { .record(typeName: "Contact", [("label", .text(label)), ("strength", .integer(strength))]) }

    private final class Objects: GesHandleResolver {
        var states: [GesHandle: GesValue] = [:]

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }
    }

    // A runtime error lands among the seen messages, so that no expectation passes over it.
    private final class Errors: GesRuntimeObserver {
        private let seen: SeenHandler

        init(_ seen: SeenHandler) { self.seen = seen }

        func runtimeError(_ diagnostic: GesDiagnostic) { seen.seen.append("error \(diagnostic.code)") }

        func subscriptionRefused(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) { seen.seen.append("refused \(target) \(reason)") }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
