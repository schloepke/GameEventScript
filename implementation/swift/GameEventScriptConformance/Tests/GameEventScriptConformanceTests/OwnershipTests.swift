// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Native sources report and take changes through host API calls the Markdown transport has no actions for: batches of
/// reported changes, the watched entries a source is told about, the changes a writable source receives, the reads the
/// host repeats across handlers, a reset that keeps native sources and the registration faults, as in the C# tests.
final class OwnershipTests: XCTestCase {
    private static let schemas = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        handle @Drone of :Contact with id :Number integer between 0 and 65535
        """

    private static func schemaSet() throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "targets.gess", text: schemas)]) }

    private static func handleTypes() throws -> [GesHandleType] { try schemaSet().handleTypes }

    private static func targetType() throws -> GesHandleType { try handleTypes()[0] }

    private static func droneType() throws -> GesHandleType { try handleTypes()[1] }

    func testAReportedBatchFiresEachWatcherOnceAndAnEmptyBatchNothing() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start(
            """
            on Watch(target as @Target, other as @Target) {
              emit on every change of target named 'changes' Changed()
              emit on creation of other Created()
              emit on removal of target Removed()
            }
            """
        ) { try $0.withHandleResolver(source, for: Self.targetType()) }
        let watch = try GameEventScriptMessage(name: "Watch", arguments: [.init(name: "target", value: .handle(target(3))), .init(name: "other", value: .handle(target(4)))])
        XCTAssertTrue(try host.receive(watch))
        try pump(host)
        XCTAssertTrue(host.isWatched("Target"))
        XCTAssertEqual(host.watchedHandles("Target"), [try target(3), try target(4)])
        XCTAssertGreaterThan(source.watchCalls, 0)

        try host.reportChanges([])
        try pump(host)
        XCTAssertEqual(seen.seen, [])

        // Two changes of one entry in one batch fire its `every change` watcher once.
        source.states[try target(3)] = contact("Alpha", 44)
        try host.reportChanges([.init(kind: .changed, handle: target(3)), .init(kind: .changed, handle: target(3))])
        try pump(host)
        XCTAssertEqual(seen.seen, ["Changed"])

        seen.seen.removeAll()
        source.states[try target(4)] = contact("Beta", 1)
        source.states[try target(3)] = nil
        try host.reportChanges([.init(kind: .created, handle: target(4)), .init(kind: .removed, handle: target(3))])
        try pump(host)
        XCTAssertEqual(seen.seen.sorted(), ["Created", "Removed"])
        XCTAssertFalse(host.isWatched("Target"))
    }

    func testTheSourceIsToldWhichEntriesAreWatched() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start("on Watch(target as @Target) { emit on change of target Changed() }") { try $0.withHandleResolver(source, for: Self.targetType()) }
        XCTAssertFalse(host.isWatched("Target"))
        XCTAssertEqual(host.watchedHandles("Target"), [])

        try send(host, "Watch", 3)
        let watches = source.watchCalls
        XCTAssertEqual(host.watchedHandles("Target"), [try target(3)])

        source.states[try target(3)] = contact("Alpha", 43)
        try host.reportChanges([.init(kind: .changed, handle: target(3))])
        try pump(host)
        XCTAssertEqual(seen.seen, ["Changed"])
        XCTAssertFalse(host.isWatched("Target"))
        XCTAssertGreaterThan(source.watchCalls, watches)
    }

    func testAReportMakesLaterReadsAskTheSourceAgain() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start("on Read(target as @Target) { emit Out(value: target.strength as :Text) }") { try $0.withHandleResolver(source, for: Self.targetType()) }
        try send(host, "Read", 3)
        source.states[try target(3)] = contact("Alpha", 50)
        try host.reportChanges([.init(kind: .changed, handle: target(3))])
        try send(host, "Read", 3)
        XCTAssertEqual(seen.seen, ["42", "50"])
    }

    func testTheHostCachesNoSourceReadAcrossHandlers() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start("on Read(target as @Target) { emit Out(value: target.strength as :Text) }") { try $0.withHandleResolver(source, for: Self.targetType()) }
        try send(host, "Read", 3)
        let reads = source.resolveCalls
        try send(host, "Read", 3)
        XCTAssertEqual(source.resolveCalls, 2 * reads)
        XCTAssertEqual(seen.seen, ["42", "42"])
    }

    func testAWritableSourceTakesTheCommitAndFiresItsWatchersOnce() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start(
            """
            on Write(target as @Target) {
              emit on change of target Changed()
              transaction { set target.strength to 7 }
              emit Out(value: target.strength as :Text)
            }
            """,
            access: .writable
        ) { try $0.withHandleSource(source, for: Self.targetType()) }
        try send(host, "Write", 3)
        XCTAssertEqual(source.commits.count, 1)
        let change = try XCTUnwrap(source.commits.first)
        XCTAssertEqual(change.kind, .changed)
        XCTAssertEqual(change.handle, try target(3))
        XCTAssertEqual(change.state.asMap?.get("strength"), .integer(7))
        // The firing is queued at the commit, ahead of the handler's later emit; the source reports nothing back.
        XCTAssertEqual(seen.seen, ["Changed", "7"])
        XCTAssertEqual(host.storageBytes, 0)
        XCTAssertTrue(host.isIdle)
    }

    func testAThrowingCommitRejectsTheBlockAsSourceFailed() throws {
        let source = Objects(failCommits: true)
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, seen) = try start(
            """
            on Write(target as @Target) {
              let result be transaction { set target.strength to 7 }
              emit Out(value: result.reason as :Text, after: target.strength as :Text)
            }
            """,
            access: .writable
        ) { try $0.withHandleSource(source, for: Self.targetType()) }
        try send(host, "Write", 3)
        XCTAssertEqual(seen.seen, ["#sourceFailed42"])
    }

    func testABlockThatFaultsLeavesNoShadowForTheNextBlock() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        source.states[try target(4)] = contact("Beta", 1)
        source.failResolve.insert(try target(4))
        let (host, _) = try start(
            """
            on Both(target as @Target, other as @Target) { transaction { set target.strength to 1; set other.strength to 2 } }
            on Add(target as @Target) { transaction { add 1 to target.strength } }
            """,
            access: .writable
        ) { try $0.withHandleSource(source, for: Self.targetType()) }
        XCTAssertTrue(try host.receive(.init(name: "Both", arguments: [.init(name: "target", value: .handle(target(3))), .init(name: "other", value: .handle(target(4)))])))
        _ = try host.runToCompletion()
        XCTAssertEqual(source.commits.count, 0)

        // The source changes the entry itself; the next block starts from that state, not from the faulted block's shadow.
        source.states[try target(3)] = contact("Alpha", 50)
        try host.reportChanges([.init(kind: .changed, handle: target(3))])
        try send(host, "Add", 3)
        XCTAssertEqual(source.commits.count, 1)
        XCTAssertEqual(source.commits.first?.state.asMap?.get("strength"), .integer(51))
        XCTAssertEqual(source.commits.first?.state.asMap?.get("label"), .text("Alpha"))
    }

    func testABlockThatWritesTwoSourcesCallsNeitherAndFiresNothing() throws {
        // One object registered for two types is still two sources: each type takes its own commit call.
        let targets = Objects()
        targets.states[try target(3)] = contact("Alpha", 42)
        targets.states[try drone(3)] = contact("Drone", 5)
        let (host, seen) = try start(
            """
            on Write(target as @Target, drone as @Drone) {
              emit on change of target Changed()
              let result be transaction { set target.strength to 7; set drone.strength to 8 }
              emit Out(value: result.reason as :Text, after: target.strength as :Text)
            }
            """,
            access: .writable
        ) { try $0.withHandleSource(targets, for: Self.targetType()).withHandleSource(targets, for: Self.droneType()) }
        XCTAssertTrue(try host.receive(.init(name: "Write", arguments: [.init(name: "target", value: .handle(target(3))), .init(name: "drone", value: .handle(drone(3)))])))
        try pump(host)
        XCTAssertTrue(targets.commits.isEmpty)
        XCTAssertEqual(seen.seen, ["#severalSources42"])
    }

    func testAFailingSourceDoesNotFireARemovalWatchAtOnce() throws {
        let source = Objects(failContains: true)
        source.states[try target(3)] = contact("Alpha", 42)
        let observer = Errors()
        let (host, seen) = try start("on Watch(target as @Target) { emit on removal of target Removed() }") {
            try $0.withHandleResolver(source, for: Self.targetType()).withRuntimeObserver(observer)
        }
        XCTAssertTrue(try host.receive(.init(name: "Watch", arguments: [.init(name: "target", value: .handle(target(3)))])))
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen, [])
        XCTAssertFalse(host.isWatched("Target"))
        XCTAssertTrue(observer.codes.contains(GesDiagnosticCodes.runtimeHandleResolveFailed))
    }

    func testAHiddenEntryHoldsNeitherCreationNorRemovalAtOnce() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        source.hidden.insert(try target(3))
        let (host, seen) = try start(
            """
            on Watch(target as @Target) {
              emit on removal of target Removed()
              emit on creation of target Created()
            }
            """
        ) { try $0.withHandleResolver(source, for: Self.targetType()) }
        try send(host, "Watch", 3)
        XCTAssertEqual(seen.seen, [])
        XCTAssertTrue(host.isWatched("Target"))
    }

    func testABlockThatWritesAHiddenEntryIsRejected() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        source.hidden.insert(try target(3))
        let (host, seen) = try start(
            """
            on Write(target as @Target) {
              let result be transaction { set target.strength to 7 }
              emit Out(value: result.reason as :Text)
            }
            """,
            access: .writable
        ) { try $0.withHandleSource(source, for: Self.targetType()) }
        try send(host, "Write", 3)
        XCTAssertEqual(source.commits.count, 0)
        XCTAssertEqual(seen.seen, ["#sourceFailed"])
    }

    func testWatchedHandlesAreKeysWithoutAVersion() throws {
        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, _) = try start(
            """
            on Watch(target as @Target, other as @Target) {
              emit on change of target Changed()
              emit on change of other Changed()
            }
            """
        ) { try $0.withHandleResolver(source, for: Self.targetType()) }
        let versioned = try target(3).withVersion(.integer(5))
        XCTAssertTrue(try host.receive(.init(name: "Watch", arguments: [.init(name: "target", value: .handle(versioned)), .init(name: "other", value: .handle(target(3)))])))
        try pump(host)
        let watched = try XCTUnwrap(host.watchedHandles("Target"))
        XCTAssertEqual(watched.count, 1)
        XCTAssertFalse(watched[0].hasVersion)
    }

    func testResetClearsTheOwnStorageButNotANativeSource() throws {
        let script = """
            on Write(target as @Target) {
              transaction { set target.strength to 7 }
              emit Out(value: target.strength as :Text)
            }
            """
        // The host's own storage has no entry yet, so the block creates one with every required field.
        let create = """
            on Write(target as @Target) {
              transaction { set target.label to 'Alpha'; set target.strength to 7 }
            }
            """
        let (owned, _) = try start(create) { try $0.withHandleStorage(Self.targetType()) }
        try send(owned, "Write", 3)
        XCTAssertGreaterThan(owned.storageBytes, 0)
        try owned.reset()
        XCTAssertEqual(owned.storageBytes, 0)

        let source = Objects()
        source.states[try target(3)] = contact("Alpha", 42)
        let (host, _) = try start(script, access: .writable) { try $0.withHandleSource(source, for: Self.targetType()) }
        try send(host, "Write", 3)
        try host.reset()
        XCTAssertEqual(source.states[try target(3)]?.asMap?.get("strength"), .integer(7))
        XCTAssertEqual(source.commits.count, 1)
    }

    // The printed layout at every line width, indentation and form, as a digest of the printer of commit ad6a8d9d0: where a
    // value stops fitting its line, with line feeds, characters of several bytes, computed fields and nested records. The same
    // digest as in the C# tests (GesOwnershipTests).
    func testPrintedStoresKeepTheirLayoutAtEveryWidth() throws {
        let schema = """
            schema :Leaf as { label: :Text max 60, size: :Number default 0, twice: :Number computed by size * 2 }
            schema :Tree as {
              name: :Text max 60 default 'new', leaves: :List(:Leaf) max 6 default [], best: :Leaf optional
              marks: :List(:Text max 12) max 8 default [], at: :Point optional
            }
            handle @Tree of :Tree with id :Text max 12
            """
        let document = """
            :Store(@Tree)
            'a': [name: "short"]
            'b
            c': [name: "two
            lines", marks: ["äöü", "漢字", "😀", "x
            y"], at: :Point(x: 1.5, y: -2)]
            'ä': [
              name: "漢字 äöü 😀 é", best: [label: "a ""quoted"" one", size: 0.1]
              leaves: [[label: "one", size: 1], [label: "line
            feed", size: -2.5], [label: "ääääääääääääääääääää", size: 1e21]]
            ]
            """
        let type = try GesSchemaSet(sources: [GesSchemaSource(name: "trees.gess", text: schema)]).handleTypes[0]
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertTrue(try host.loadStores(document).isCommitted)
        var digest: UInt64 = 14_695_981_039_346_656_037
        for width in Array(1...260) + [Int(Int32.max)] {
            for indentation in [0, 2, 3] {
                for blocks in [false, true] {
                    let printed = try host.printStores(format: GesDocumentFormat(indentation: indentation, lineWidth: width, blocks: blocks))
                    for unit in printed.utf8 { digest = (digest ^ UInt64(unit)) &* 1_099_511_628_211 }
                    XCTAssertTrue(try host.loadStores(printed).isCommitted)
                }
            }
        }
        XCTAssertEqual(String(digest, radix: 16), "8ee725cab5930021")
    }

    func testPrintingReadsEachKindOfSource() throws {
        // A read-only source prints nothing before its first applied report, then what it reads, in key order.
        let source = Objects()
        source.states[try target(9)] = contact("Alpha", 42)
        source.states[try target(3)] = contact("Beta", 0)
        source.hidden.insert(try target(5))
        source.states[try target(5)] = contact("Hidden", 1)
        let (host, _) = try start("on Read(target as @Target) { }") { try $0.withHandleResolver(source, for: Self.targetType()) }
        XCTAssertEqual(try host.printStores(["Target"]), ":Store(@Target)\n")
        try host.reportChanges([.init(kind: .changed, handle: target(9))])
        try pump(host)
        XCTAssertEqual(try host.printStores(["Target"]), ":Store(@Target)\n3: [label: \"Beta\", strength: 0]\n9: [label: \"Alpha\", strength: 42]\n")
        XCTAssertEqual(try host.printStores(), "")

        // A writable source prints what it holds and loads it back; the host's own storage prints its entries.
        let writable = Objects()
        writable.states[try target(1)] = contact("One", 1)
        let (written, _) = try start("on Read(target as @Target) { }", access: .writable) { try $0.withHandleSource(writable, for: Self.targetType()) }
        let printed = try written.printStores(["Target"])
        XCTAssertEqual(printed, ":Store(@Target)\n1: [label: \"One\", strength: 1]\n")
        writable.states.removeAll()
        XCTAssertTrue(try written.loadStores(printed).isCommitted)
        XCTAssertEqual(try written.printStores(["Target"]), printed)
        XCTAssertEqual(try written.printStores(), "")

        let (stored, _) = try start("on Read(target as @Target) { transaction { set target.label to 'Two'; set target.strength to 0 } }", access: .writable) {
            try $0.withHandleStorage(Self.targetType()).withHandleStorage(Self.droneType())
        }
        try send(stored, "Read", 2)
        XCTAssertEqual(try stored.printStores(), ":Store(@Drone, @Target)\n@Target {\n  2: [label: \"Two\", strength: 0]\n}\n")

        // A cache is not owned, and a callback cannot print.
        let (cached, _) = try start("on Read(target as @Target) { }") { try $0.withHandleResolver(Objects(cached: true), for: Self.targetType()) }
        XCTAssertEqual(try cached.printStores(), "")
        XCTAssertThrowsError(try cached.printStores(["Target"])) { Self.assertInvalidArgument($0) }
        let printing = PrintingHandler(host)
        _ = try host.subscribe(.init(name: "Print"), handler: printing)
        XCTAssertTrue(try host.receive(.init(name: "Print", arguments: [])))
        try pump(host)
        XCTAssertTrue(printing.refused)
    }

    // The Markdown adapter reports every pending answer as arrived before each step, which would release the message anyway.
    func testALatestMessageThatReplacesTheOnlyHeldOneIsDispatchedAtOnce() throws {
        let source = Objects(cached: true)
        source.pending.insert(try target(3))
        source.states[try target(4)] = contact("Beta", 7)
        let (host, seen) = try start("on Seen(target as @Target resolved) { emit Out(value: target.label) }") { try $0.withHandleResolver(source, for: Self.targetType()) }
        XCTAssertTrue(try host.receive(.init(name: "Seen", arguments: [.init(name: "target", value: .handle(target(3)))]), source: 1, route: 2, latestReplaces: true))
        XCTAssertEqual(try host.runToCompletion().state, .waiting)
        XCTAssertEqual(host.heldMessageCount, 1)
        XCTAssertTrue(try host.receive(.init(name: "Seen", arguments: [.init(name: "target", value: .handle(target(4)))]), source: 1, route: 2, latestReplaces: true))
        try pump(host)
        XCTAssertEqual(host.heldMessageCount, 0)
        XCTAssertEqual(seen.seen, ["Beta"])
    }

    func testReportsAndSecondSourcesAreFaults() throws {
        let source = Objects()
        let type = try Self.targetType()
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withHandleResolver(source, for: type).withHandleSource(source, for: type)) { Self.assertInvalidArgument($0) }
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withHandleStorage(type).withHandleResolver(source, for: type)) { Self.assertInvalidArgument($0) }
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withHandleSource(Objects(cached: true), for: type)) { Self.assertInvalidArgument($0) }

        // The host's own storage is no native source, so nothing reports changes to it.
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        XCTAssertThrowsError(try host.reportChanges([.init(kind: .changed, handle: target(1))])) { Self.assertInvalidArgument($0) }
        let drone = try GesHandle(typeName: "Drone", id: .integer(1))
        XCTAssertThrowsError(try host.reportChanges([.init(kind: .changed, handle: drone)])) { Self.assertInvalidArgument($0) }
    }

    func testTheHostNamespaceNeedsTheLibrary() throws {
        let source = "on Go { emit Out(value: :host.storage().bytes as :Text) }"
        XCTAssertThrowsError(try GesProgramBuilder().addScript(source).compile()) { error in
            XCTAssertEqual((error as? GesCompileError)?.diagnostics.first?.code, "validate.missingCallable")
        }
        XCTAssertNoThrow(try GesProgramBuilder().withExternalTypeCatalog(GesHostLibrary.catalog()).addScript(source).compile())
    }

    private static func assertInvalidArgument(_ error: any Error, file: StaticString = #filePath, line: UInt = #line) {
        guard case .invalidArgument = error as? GesApiError else { return XCTFail("Expected invalidArgument, got \(error)", file: file, line: line) }
    }

    private func start(_ script: String, access: GesHandleAccess = .unknown, _ configure: (GesHostBuilder) throws -> GesHostBuilder) throws -> (GameEventScriptHost, SeenHandler) {
        let program: GameEventScriptProgram
        do {
            program = try GesProgramBuilder().importHandles(Self.schemaSet(), access: access).addScript(script).compile()
        } catch let error as GesCompileError {
            XCTFail(error.diagnostics.map { "\($0.code) \($0.message)" }.joined(separator: "; "))
            throw error
        }
        let host = try configure(GameEventScriptHost.makeBuilder()).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let seen = SeenHandler()
        for name in ["Created", "Removed", "Changed"] { _ = try host.subscribe(.init(name: name), handler: seen) }
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        _ = try host.subscribe(.init(name: "Out", parameters: ["value", "after"]), handler: seen)
        return (host, seen)
    }

    private func send(_ host: GameEventScriptHost, _ name: String, _ id: Int64) throws {
        XCTAssertTrue(try host.receive(.init(name: name, arguments: [.init(name: "target", value: .handle(target(id)))])))
        try pump(host)
    }

    private func pump(_ host: GameEventScriptHost) throws { XCTAssertEqual(try host.runToCompletion().state, .completed) }

    private func target(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Target", id: .integer(id)) }

    private func drone(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Drone", id: .integer(id)) }

    private func contact(_ label: String, _ strength: Int64) -> GesValue {
        .record(typeName: "Contact", [(key: "label", value: .text(label)), (key: "strength", value: .integer(strength))])
    }

    private final class Objects: GesHandleSource {
        var states: [GesHandle: GesValue] = [:]
        var commits: [GesHandleChange] = []
        var watchCalls = 0
        var resolveCalls = 0
        var failResolve: Set<GesHandle> = []
        var hidden: Set<GesHandle> = []
        var pending: Set<GesHandle> = []
        let failCommits: Bool
        let failContains: Bool
        let cached: Bool

        init(failCommits: Bool = false, failContains: Bool = false, cached: Bool = false) {
            self.failCommits = failCommits
            self.failContains = failContains
            self.cached = cached
        }

        var authority: GesHandleAuthority { cached ? .cache : .authoritative }

        func resolve(_ call: GesHandleResolveCall) throws {
            resolveCalls += 1
            if failResolve.contains(call.handle) { throw OfflineError() }
            if pending.contains(call.handle) {
                try call.setPending()
            } else if hidden.contains(call.handle) {
                try call.setNotVisible()
            } else if let state = states[call.handle] {
                try call.setState(state)
            } else {
                try call.setMissing()
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { states.keys.sorted() }

        func contains(_ handle: GesHandle) throws -> Bool? {
            if failContains { throw OfflineError() }
            return nil
        }

        func watchesChanged(_ host: GameEventScriptHost) throws { watchCalls += 1 }

        func commit(_ changes: [GesHandleChange]) throws {
            if failCommits { throw OfflineError() }
            for change in changes {
                commits.append(change)
                states[change.handle] = change.kind == .removed ? nil : change.state
            }
        }
    }

    private struct OfflineError: Error {}

    private final class PrintingHandler: GesNativeMessageHandler {
        let host: GameEventScriptHost
        var refused = false

        init(_ host: GameEventScriptHost) { self.host = host }

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
            do {
                _ = try host.printStores()
            } catch GesApiError.invalidOperation {
                refused = true
            }
        }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
            if message.arguments.count == 0 {
                seen.append(message.name)
            } else {
                seen.append((0..<message.arguments.count).map { message.arguments.getAsText($0) }.joined())
            }
        }
    }
}
