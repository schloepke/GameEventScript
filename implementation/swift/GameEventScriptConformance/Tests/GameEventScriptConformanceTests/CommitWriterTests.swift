// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The commit writer of a host's own storage (specs/HostRuntime.md#commit-writer): what the Markdown transport cannot say, the
/// calls the host refuses meanwhile, the end of the commit object, a fatal error of the writer or a source on every kind of
/// transaction and the replay of random transactions into a second store. Reading a property of the commit after the call
/// traps, which a test cannot observe; the C# tests check that its counterpart throws. Mirrors the C# tests
/// (GesCommitWriterTests).
final class CommitWriterTests: XCTestCase {
    private static let schemas = """
        schema :Step as { title: :Text max 16, done: :Boolean default false }
        schema :Flow as {
          name: :Text max 16 default 'new'
          points: :Number integer between -1000 and 1000 default 0
          ratio: :Number default 0
          note: :Text max 16 optional
          steps: :List(:Step) max 4 default []
          stepCount: :Number computed by steps[:count]
        }
        schema :Page as { label: :Text max 16 default 'page', rank: :Number integer between 0 and 9 default 0 }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Page of :Page attached to @Flow with part :Number integer between 0 and 99
        handle @Plain of :Page with id :Text max 8
        handle @Remote of :Page with id :Number integer between 0 and 9
        """

    private static let script = """
        module main
        record :Tally as { count: :Number default 0 }
        handle @Tally of :Tally with id :Number integer between 0 and 9
        on Block(flow as @Flow, page as @Page, plain as @Plain, n as :Number) {
          let t be transaction {
            add n to flow.points
            set plain.rank to 3
            set flow.name to 'b{n}'
            append :Record('Step', [title: 's{n}']) to flow.steps
            add 1 to @Tally(1).count
          }
          emit Out(reason: t.reason as :Text, points: flow.points as :Text)
        }
        """

    private var types: [String: GesHandleType] = [:]
    private var transaction: Int64 = 0

    override func setUpWithError() throws {
        for type in try GesSchemaSet(parsing: Self.schemas).handleTypes { types[type.name] = type }
    }

    private static func flow(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Flow", id: .integer(id)) }

    private static func page(_ root: Int64, _ part: Int64) throws -> GesHandle { try GesHandle(typeName: "Page", attachedTo: flow(root), part: .integer(part)) }

    private static func plain(_ id: String) throws -> GesHandle { try GesHandle(typeName: "Plain", id: .text(id)) }

    private static func flowState(_ name: String, _ points: Int64) -> GesValue { .record(typeName: "Flow", [("name", .text(name)), ("points", .integer(points))]) }

    private static func label(_ text: String) -> GesValue { .record(typeName: "Page", [("label", .text(text))]) }

    private static func operation(_ verb: GesChangeVerb, _ entry: GesHandle, _ path: String? = nil, _ operand: GesValue = .nothing) throws -> GesChangeOperation {
        try GesChangeOperation(verb: verb, typeName: entry.typeName, entry: entry, path: path, operand: operand)
    }

    func testOneWriterPerBuilderHearsOnlyTheHostsOwnStorage() throws {
        let writer = Writer()
        let builder = GameEventScriptHost.makeBuilder()
        XCTAssertTrue(builder === (try builder.withCommitWriter(writer)))
        XCTAssertThrowsError(try builder.withCommitWriter(writer))
        XCTAssertThrowsError(try builder.withCommitWriter(Writer()))

        // Without a type in its own storage the host never calls it, a native source included.
        let source = Objects()
        source.states[try Self.flow(1)] = Self.flowState("one", 1)
        let host = try builder.withHandleSource(source, for: types["Flow"]!).withHandleStorage(types["Plain"]!).build().startForTest()
        XCTAssertEqual(try submit(host, Self.operation(.add, Self.flow(1), "points", .integer(1))), GesTransactionReason.none)
        XCTAssertEqual(source.commits, 1)
        XCTAssertEqual(writer.calls, 0)

        // Hosts of one builder share the writer, which tells them apart by the commit.
        var hosts: [GameEventScriptHost] = []
        let shared = Writer { hosts.append($0.host) }
        let sharing = try GameEventScriptHost.makeBuilder().withHandleStorage(types["Plain"]!).withCommitWriter(shared)
        let first = try sharing.build().startForTest()
        let second = try sharing.build().startForTest()
        _ = try submit(second, Self.operation(.set, Self.plain("a"), nil, Self.label("A")))
        _ = try submit(first, Self.operation(.set, Self.plain("a"), nil, Self.label("A")))
        XCTAssertEqual(hosts.count, 2)
        XCTAssertTrue(hosts[0] === second && hosts[1] === first)
    }

    func testTheHostRefusesToPumpResetLoadAndPrintDuringTheCall() throws {
        var refused = 0
        var reads: [String] = []
        let types = types
        let writer = Writer { commit in
            let host = commit.host
            let calls: [() throws -> Void] = [
                { _ = try host.executeFrame(opcodeBudget: 100) }, { _ = try host.runToCompletion() }, { _ = try host.start() }, { try host.reset() }, { try host.reset(keepStorage: true) },
                { try host.loadStores(":Store(@Plain)\n") }, { _ = try host.printStores() }, { _ = try host.snapshotStores() },
            ]
            for call in calls {
                XCTAssertTrue(Self.isInvalidOperation(call))
                refused += 1
            }

            // Reads see the state before the transaction.
            var labels: [String] = []
            for entry in try host.storedEntries(types["Plain"]!) { labels.append(entry.state.asMap?.get("label")?.asText ?? "") }
            reads.append("\(labels.joined(separator: ","))|\(try host.storedState(Self.plain("a")) == nil)")
            for names in [["Remote"], ["Nowhere"], ["Transaction"], ["Plain", "Plain"]] {
                XCTAssertThrowsError(try commit.printStores(names)) { error in
                    guard case .invalidArgument = error as? GesApiError else { return XCTFail("\(error)") }
                }
                XCTAssertThrowsError(try commit.printStoresUtf8(names)) { error in
                    guard case .invalidArgument = error as? GesApiError else { return XCTFail("\(error)") }
                }
            }
        }
        let host = try builder().withCommitWriter(writer).build().startForTest()
        XCTAssertEqual(try submit(host, Self.operation(.set, Self.plain("a"), nil, Self.label("A"))), GesTransactionReason.none)
        // A load runs outside the pump, and nothing else marks its call.
        XCTAssertTrue(try host.loadStores(":Store(@Plain)\nb: [label: 'B']\n").isCommitted)
        XCTAssertEqual(refused, 16)
        XCTAssertEqual(reads, ["|true", "A|false"])
        // The host works as before afterwards.
        XCTAssertEqual(try host.printStores(["Plain"]), ":Store(@Plain)\nb: [label: \"B\"]\n")
        XCTAssertEqual(try submit(host, Self.operation(.remove, Self.plain("b"))), GesTransactionReason.none)

        // A loading host refuses to start from the call as well; a native source's commit counts as a callback, too.
        writer.onWrite = { commit in XCTAssertTrue(Self.isInvalidOperation { _ = try commit.host.start() }) }
        let loading = try builder().withCommitWriter(writer).build()
        XCTAssertTrue(try loading.loadStores(":Store(@Plain)\nb: [label: 'B']\n").isCommitted)
        XCTAssertEqual(try loading.start().state, .ready)
        weak var owner: GameEventScriptHost?
        let source = Objects()
        source.onCommit = {
            XCTAssertTrue(Self.isInvalidOperation { _ = try owner!.executeFrame(opcodeBudget: 100) })
            XCTAssertTrue(Self.isInvalidOperation { _ = try owner!.printStores() })
            XCTAssertTrue(Self.isInvalidOperation { try owner!.loadStores(":Store(@Flow)\n") })
            XCTAssertTrue(Self.isInvalidOperation { try owner!.reset() })
        }
        let sourced = try GameEventScriptHost.makeBuilder().withHandleSource(source, for: types["Flow"]!).build().startForTest()
        owner = sourced
        XCTAssertTrue(try sourced.loadStores(":Store(@Flow)\n1: [name: 'one']\n").isCommitted)
        XCTAssertEqual(source.commits, 1)
    }

    func testTheCommitEndsWithTheCall() throws {
        var kept: GesStorageCommit?
        var changes: [GesCommitChange] = []
        let writer = Writer { commit in
            kept = commit
            XCTAssertEqual(commit.types, ["Flow"])
            changes = commit.changes
        }
        let host = try builder().withCommitWriter(writer).build().startForTest()
        XCTAssertEqual(try submit(host, Self.operation(.set, Self.flow(1), nil, Self.flowState("one", 0))), GesTransactionReason.none)
        XCTAssertTrue(Self.isInvalidOperation { _ = try kept!.printStores() })
        XCTAssertTrue(Self.isInvalidOperation { _ = try kept!.printStoresUtf8() })

        // The handle and the state stay: the stored fields, without the computed one and the absent optional one.
        let change = try XCTUnwrap(changes.first)
        XCTAssertEqual(change.handle.description, "@Flow:1")
        XCTAssertEqual(change.revision, 1)
        let map = try XCTUnwrap(change.state.asMap)
        XCTAssertEqual((0..<map.length).map { map.key(at: $0) }, ["name", "points", "ratio", "steps"])
        XCTAssertEqual(map.get("name")?.asText, "one")
    }

    // The four kinds of transaction, each with a fatal error of the writer and of a native source: nothing moves, nobody hears
    // of it and no key is kept; the error reaches the caller of the pump or of the load, or ends the script's handler.
    func testAFatalErrorMovesNothing() throws {
        for native in [false, true] {
            for kind in [GesStorageCommitKind.block, .changeRequest, .compensation, .load] { try checkFatalError(kind, native) }
        }
    }

    private func checkFatalError(_ kind: GesStorageCommitKind, _ native: Bool) throws {
        let label = "\(kind) \(native)"
        var failing = false

        func fail() throws {
            if failing { throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.") }
        }

        let writer = Writer { _ in try fail() }
        let source = Objects()
        source.onCommit = fail
        let listener = Listener()
        let observer = Observer()
        let builder = try GameEventScriptHost.makeBuilder().withCompensationWindow(1_000_000).withStoreListener(listener, for: "Flow").withRuntimeObserver(observer).withHandleStorage(types["Plain"]!)
        if native {
            try builder.withHandleSource(source, for: types["Flow"]!).withHandleStorage(types["Remote"]!)
        } else {
            try builder.withHandleStorage(types["Flow"]!).withHandleStorage(types["Page"]!).withCommitWriter(writer)
        }
        let host = try builder.build()
        _ = try host.load(program("on Keyed(flow as @Flow) { transaction keyed by 'k' { add 1 to flow.points }; emit Out() }\non Next { emit Out() }"))
        let outs = Handler()
        _ = try host.subscribe(.init(name: "Out", parameters: []), handler: outs)
        XCTAssertEqual(try host.start().state, .ready)
        let answers = Answers()
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: 7, operations: [Self.operation(.set, Self.flow(1), nil, Self.flowState("one", 5))]), sink: answers)
        _ = try host.runToCompletion()
        XCTAssertEqual(answers.reasons, [.none], label)

        func state() throws -> String {
            let stored = native ? nil : try host.storedState(Self.flow(1))
            let fields = native ? source.states[try Self.flow(1)] : stored?.state
            return "\(fields?.asMap?.get("points")?.asInteger ?? -1) \(stored?.handle.description ?? "") \(host.storageBytes) \(host.lastTransactionId) \(try host.printStores())"
        }

        let before = try state()
        listener.calls = 0
        observer.transactions = 0
        answers.reasons = []

        failing = true
        if kind == .block {
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Keyed", arguments: [.init(name: "flow", value: .handle(Self.flow(1)))])))
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Next", arguments: [])))
            let result = try host.runToCompletion()
            // The VM turns it into the handler's runtime error, and the host goes on with the next message.
            XCTAssertEqual(result.diagnostic?.code, "disk.unknown", label)
            XCTAssertEqual(observer.errors, ["disk.unknown"], label)
            XCTAssertEqual(outs.calls, 1, label)
        } else {
            if kind == .changeRequest {
                let request = try GesChangeRequest(author: 1, transaction: 8, operations: [Self.operation(.add, Self.flow(1), "points", .integer(1))], key: .text("k"))
                host.submitChangeRequest(request, sink: answers)
            }
            if kind == .compensation { host.compensateChangeRequest(try GesCompensationRequest(author: 1, transaction: 7, typeName: "Flow"), sink: answers) }
            XCTAssertThrowsError(
                try { if kind == .load { try host.loadStores(":Store(@Flow)\n2: [name: 'two']\n") } else { _ = try host.runToCompletion() } }(),
                label
            ) { error in
                XCTAssertEqual((error as? GesExtensionFaultError)?.diagnostic.code, "disk.unknown", label)
            }
            XCTAssertEqual(observer.errors, [], label)
        }

        XCTAssertEqual(try state(), before, label)
        XCTAssertEqual(listener.calls, 0, label)
        XCTAssertEqual(observer.transactions, 0, label)
        XCTAssertEqual(answers.reasons, [], label)
        XCTAssertFalse(host.knowsKey(1, .text("k")), label)
        XCTAssertFalse(host.knowsKey(0, .text("k")), label)
    }

    // A fatal error a source throws while a load lists or resolves its current entries reaches the caller of the load, which
    // changes nothing and leaves no open block behind, while an ordinary one rejects the load.
    func testAFatalErrorWhileALoadReadsItsSourceChangesNothing() throws {
        for lists in [true, false] {
            for fatal in [true, false] { try checkFailingRead(lists: lists, fatal: fatal) }
        }
    }

    private func checkFailingRead(lists: Bool, fatal: Bool) throws {
        let label = "\(lists) \(fatal)"
        let source = Objects()
        let listener = Listener()
        let observer = Observer()
        let builder = try GameEventScriptHost.makeBuilder().withStoreListener(listener, for: "Flow").withRuntimeObserver(observer)
        let host = try builder.withHandleSource(source, for: types["Flow"]!).withHandleStorage(types["Plain"]!).build()
        XCTAssertEqual(try host.start().state, .ready, label)
        XCTAssertTrue(try host.loadStores(":Store(@Flow)\n1: [name: 'one']\n2: [name: 'two']\n").isCommitted, label)
        let before = try host.printStores(["Flow", "Plain"])
        let id = host.lastTransactionId
        let calls = listener.calls
        let commits = source.commits
        let transactions = observer.transactions

        func fail() throws {
            if fatal { throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.") }
            throw DiskError()
        }

        // The second entry fails, so the first one's shadow already stands.
        var resolved = 0
        if lists {
            source.onList = fail
        } else {
            source.onResolve = {
                resolved += 1
                if resolved == 2 { try fail() }
            }
        }
        let document = ":Store(@Flow, @Plain)\n@Flow {\n  3: [name: 'three']\n}\n@Plain {\n  'p': [rank: 1]\n}\n"
        if fatal {
            XCTAssertThrowsError(try host.loadStores(document), label) { error in
                XCTAssertEqual((error as? GesExtensionFaultError)?.diagnostic.code, "disk.unknown", label)
            }
            XCTAssertEqual(observer.transactions, transactions, label)
            XCTAssertEqual(host.lastTransactionId, id, label)
        } else {
            XCTAssertEqual(try host.loadStores(document).reason, .sourceFailed, label)
        }
        source.onList = {}
        source.onResolve = {}

        XCTAssertEqual(try host.printStores(["Flow", "Plain"]), before, label)
        XCTAssertEqual(listener.calls, calls, label)
        XCTAssertEqual(source.commits, commits, label)
        XCTAssertEqual(observer.errors, [], label)
        XCTAssertTrue(try host.loadStores(":Store(@Flow)\n3: [name: 'three']\n").isCommitted, label)
        XCTAssertEqual(Array(source.states.keys), [try Self.flow(3)], label)
    }

    // An answer that does not fit the type rejects the load like an ordinary failure; the same failure of another host that
    // the source asks is the source's own fatal error.
    func testAnInvalidAnswerRejectsALoadAndTheOneOfAnotherHostReachesTheCaller() throws {
        let source = Objects()
        source.states[try Self.flow(1)] = .integer(1)
        let host = try GameEventScriptHost.makeBuilder().withHandleSource(source, for: types["Flow"]!).build().startForTest()
        XCTAssertEqual(try host.loadStores(":Store(@Flow)\n").reason, .sourceFailed)

        let other = try GameEventScriptHost.makeBuilder().withHandleSource(source, for: types["Flow"]!).build().startForTest()
        for lists in [true, false] {
            let outer = Objects()
            outer.states[try Self.flow(1)] = Self.flowState("one", 1)
            let ask = { _ = try other.printStores(["Flow"]) }
            if lists { outer.onList = ask } else { outer.onResolve = ask }
            let asking = try GameEventScriptHost.makeBuilder().withHandleSource(outer, for: types["Flow"]!).build().startForTest()
            XCTAssertThrowsError(try asking.loadStores(":Store(@Flow)\n")) { error in
                XCTAssertEqual((error as? any GesFatalRuntimeError)?.diagnostic.code, GesDiagnosticCodes.runtimeInvalidHandleState)
            }
            XCTAssertEqual(asking.lastTransactionId, 0)
        }
    }

    // A source that fails while a change request replays rejects it with #sourceFailed, an invalid answer included, as it does a store
    // load; a fatal error reaches the caller of the pump with its own code. Both change nothing, close the block, free the key and
    // leave the host usable, and an ordinary failure does not keep the frame from the next request
    // (specs/HostRuntime.md#change-requests).
    func testASourceThatFailsWhileARequestReplaysRejectsIt() throws {
        for lists in [true, false] {
            let source = Objects()
            source.states[try Self.flow(1)] = Self.flowState("one", 1)
            source.states[try Self.flow(2)] = Self.flowState("two", 2)
            let observer = Observer()
            let host = try GameEventScriptHost.makeBuilder().withRuntimeObserver(observer).withHandleSource(source, for: types["Flow"]!).withHandleStorage(types["Plain"]!).build().startForTest()
            let operations =
                lists
                ? [try GesChangeOperation(verb: .removeAll, typeName: "Flow", entry: nil, path: nil, operand: .nothing)]
                : [try Self.operation(.add, Self.flow(1), "points", .integer(1)), try Self.operation(.add, Self.flow(2), "points", .integer(1))]

            for failure in ["ordinary", "invalid", "fatal", "other host"] {
                let label = "\(failure), lists \(lists)"
                let id = host.lastTransactionId
                let logged = observer.transactions
                let second = try Self.flow(2)
                let fail = {
                    switch failure {
                    case "ordinary": throw DiskError()
                    case "fatal": throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.")
                    default: _ = try self.failingHost().printStores(["Flow"])
                    }
                }
                if failure == "invalid" {
                    source.states[second] = .integer(1)
                } else if lists {
                    source.onList = fail
                } else {
                    var resolved = 0
                    source.onResolve = {
                        resolved += 1
                        if resolved == 2 { try fail() }
                    }
                }
                let answers = Answers()
                transaction += 2
                host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction - 1, operations: operations, key: .text("k")), sink: answers)
                host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: [Self.operation(.set, Self.plain("a"), nil, Self.label(failure))]), sink: answers)
                if failure == "ordinary" || failure == "invalid" {
                    _ = try host.runToCompletion()
                    XCTAssertEqual(answers.reasons, [.sourceFailed, .none], label)
                    XCTAssertEqual(host.lastTransactionId, id + 2, label)
                    XCTAssertEqual(observer.transactions, logged + 2, label)
                } else {
                    XCTAssertThrowsError(try host.runToCompletion(), label) { error in
                        XCTAssertEqual((error as? any GesFatalRuntimeError)?.diagnostic.code, failure == "fatal" ? "disk.unknown" : GesDiagnosticCodes.runtimeHandleResolveFailed, label)
                    }
                    XCTAssertEqual(answers.reasons, [], label)
                    XCTAssertEqual(host.lastTransactionId, id, label)
                    XCTAssertEqual(observer.transactions, logged, label)
                    XCTAssertNoThrow(try host.printStores(["Plain"]), label)
                    _ = try host.runToCompletion()
                    XCTAssertEqual(answers.reasons, [.none], label)
                }
                source.onList = {}
                source.onResolve = {}
                source.states[second] = Self.flowState("two", 2)
                XCTAssertEqual(source.commits, 0, label)
                XCTAssertEqual(source.states.count, 2, label)
                XCTAssertEqual(try host.printStores(["Plain"]), ":Store(@Plain)\na: [label: \"\(failure)\"]\n", label)
            }

            let last = Answers()
            transaction += 1
            host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations, key: .text("k")), sink: last)
            _ = try host.runToCompletion()
            XCTAssertEqual(last.reasons, [.none])
            XCTAssertEqual(source.commits, 1)
            XCTAssertEqual(source.states.count, lists ? 0 : 2)
        }
    }

    // A compensation reads the source as a request does: a failure answers #conflict, the first answer a repeat gets again, and a
    // fatal error leaves no answer behind.
    func testASourceThatFailsWhileACompensationReadsAnswersConflict() throws {
        for fatal in [true, false] {
            let source = Objects()
            source.states[try Self.flow(1)] = Self.flowState("one", 1)
            let host = try GameEventScriptHost.makeBuilder().withHandleSource(source, for: types["Flow"]!).withCompensationWindow(1_000_000).build().startForTest()
            XCTAssertEqual(try submit(host, Self.operation(.add, Self.flow(1), "points", .integer(1))), .none)
            let request = try GesCompensationRequest(author: 1, transaction: transaction, typeName: "Flow")
            source.onResolve = {
                if fatal { throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.") }
                throw DiskError()
            }
            let answers = Answers()
            host.compensateChangeRequest(request, sink: answers)
            if fatal {
                XCTAssertThrowsError(try host.runToCompletion()) { error in XCTAssertEqual((error as? GesExtensionFaultError)?.diagnostic.code, "disk.unknown") }
            } else {
                _ = try host.runToCompletion()
            }
            XCTAssertNoThrow(try host.printStores())
            XCTAssertEqual(answers.reasons, fatal ? [] : [.conflict])
            source.onResolve = {}
            host.compensateChangeRequest(request, sink: answers)
            _ = try host.runToCompletion()
            XCTAssertEqual(answers.reasons, fatal ? [.none] : [.conflict, .conflict])
            XCTAssertEqual(source.states[try Self.flow(1)]?.asMap?.get("points"), .integer(fatal ? 1 : 2))
        }
    }

    // A host whose own source fails, whose failure is fatal for a host that asks it.
    private func failingHost() throws -> GameEventScriptHost {
        let source = Objects()
        source.onList = { throw DiskError() }
        return try GameEventScriptHost.makeBuilder().withHandleSource(source, for: types["Flow"]!).build().startForTest()
    }

    // An ordinary failure of a writer or a source frees the key of the request, so a repeat tries again.
    func testAFailedWriteFreesTheKey() throws {
        for native in [false, true] {
            var failing = true

            func fail() throws {
                if failing { throw DiskError() }
            }

            let source = Objects()
            source.onCommit = fail
            let builder = GameEventScriptHost.makeBuilder()
            if native {
                try builder.withHandleSource(source, for: types["Flow"]!)
            } else {
                try builder.withHandleStorage(types["Flow"]!).withCommitWriter(Writer { _ in try fail() })
            }
            let host = try builder.build().startForTest()
            let answers = Answers()

            func request(_ transaction: Int64) throws -> GesChangeRequest {
                try GesChangeRequest(author: 1, transaction: transaction, operations: [Self.operation(.set, Self.flow(1), nil, Self.flowState("one", 5))], key: .text("k"))
            }

            host.submitChangeRequest(try request(1), sink: answers)
            _ = try host.runToCompletion()
            failing = false
            host.submitChangeRequest(try request(2), sink: answers)
            host.submitChangeRequest(try request(3), sink: answers)
            _ = try host.runToCompletion()
            XCTAssertEqual(answers.reasons, [.sourceFailed, .none, .none])
            XCTAssertEqual(host.lastTransactionId, 2)
        }
    }

    // Random transactions of every kind, some of them refused by the writer: the changes replayed into a second store print the
    // bytes the host prints, and so does the commit's own print before the transaction counts.
    func testTheReplayedChangesPrintTheBytesOfTheHost() throws {
        var random = Generator(state: 0x5EED)
        var replay: [GesHandle: GesValue] = [:]
        var revisions: [String: Int64] = [:]
        var printed = ""
        var failing = false
        var kinds = Set<GesStorageCommitKind>()
        let names = ["Flow", "Page", "Plain"]
        let writer = Writer { commit in
            kinds.insert(commit.kind)
            XCTAssertEqual(commit.transactionId, commit.host.lastTransactionId + 1)
            printed = try commit.printStores(names) + commit.printStores()
            if failing { throw DiskError() }
            var types: [String] = []
            for change in commit.changes {
                let name = change.handle.typeName
                if !types.contains(name) { types.append(name) }
                // The revisions of one type follow each other, also over a refused transaction.
                if name != "Plain" { revisions[name, default: 0] += 1 }
                XCTAssertEqual(change.revision, revisions[name] ?? 0)
                XCTAssertEqual(replay[change.handle] != nil, change.kind != .created)
                replay[change.handle] = change.kind == .removed ? nil : change.state
            }
            XCTAssertEqual(commit.types, types)
        }
        let host = try builder().withCommitWriter(writer).withCompensationWindow(1_000_000_000).build().startForTest()
        _ = try host.load(program(Self.script))
        let answers = Answers()
        var documents = [":Store(@Flow, @Page, @Plain)\n"]

        func replayed() throws -> String {
            try GesStore.text(names.map { name in try GesStore(types[name]!, entries: replay.filter { $0.key.typeName == name }.map { (handle: $0.key, state: $0.value) }) })
        }

        var refused = 0
        for round in 0..<600 {
            let calls = writer.calls
            let before = try host.printStores(names)
            failing = random.next(6) == 0
            switch random.next(8) {
            case 0:
                let flow = try Self.flow(random.next(6))
                let root = random.next(6)
                let page = try Self.page(root, random.next(4))
                let plain = try Self.plain("p\(random.next(5))")
                let arguments: [GesMessageArgument] = try [
                    .init(name: "flow", value: .handle(flow)), .init(name: "page", value: .handle(page)), .init(name: "plain", value: .handle(plain)), .init(name: "n", value: .integer(random.next(20))),
                ]
                XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Block", arguments: arguments)))
            case 1:
                host.compensateChangeRequest(try GesCompensationRequest(author: 1, transaction: max(1, Int64(round) - random.next(4)), typeName: "Flow"), sink: answers)
            case 2:
                try host.loadStores(documents[Int(random.next(documents.count))])
            default:
                var operations: [GesChangeOperation] = []
                for _ in 0..<(1 + random.next(4)) { operations.append(try Self.randomOperation(&random)) }
                host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: Int64(round) + 1, operations: operations), sink: answers)
            }

            _ = try host.runToCompletion()
            let text = try host.printStores(names)
            XCTAssertEqual(text, try replayed(), "round \(round)")
            if writer.calls == calls {
                XCTAssertEqual(text, before, "round \(round) changed the stores without a call")
            } else if failing {
                refused += 1
                XCTAssertEqual(text, before)
            } else {
                XCTAssertEqual(printed, try text + host.printStores(), "round \(round)")
            }
            if random.next(10) == 0 { documents.append(text) }
        }

        XCTAssertEqual(kinds.count, 4)
        XCTAssertGreaterThan(refused, 20)
    }

    private static func randomOperation(_ random: inout Generator) throws -> GesChangeOperation {
        let flow = try flow(random.next(6))
        let root = random.next(6)
        let page = try page(root, random.next(4))
        let plain = try plain("p\(random.next(5))")
        switch random.next(12) {
        case 0:
            let name = "n\(random.next(3))"
            return try operation(.set, flow, nil, flowState(name, random.next(3)))
        case 1: return try operation(.remove, flow)
        case 2:
            let ratios = [-0.0, 0.0, 1.5, 1.0, 1e300]
            return try operation(.set, flow, "ratio", .float(ratios[Int(random.next(5))]))
        case 3: return try operation(.set, flow, "note", random.next(2) == 0 ? .nothing : .text("it's \(random.next(3))"))
        case 4:
            let title = "t\(random.next(3))"
            return try operation(.append, flow, "steps", .record(typeName: "Step", [("title", .text(title)), ("done", .boolean(random.next(2) == 0))]))
        case 5: return try operation(.add, flow, "points", .integer(random.next(4)))
        case 6: return try operation(.set, page, nil, label("l\(random.next(2))"))
        case 7: return try operation(.remove, page)
        case 8: return try operation(.set, page, "rank", .integer(random.next(3)))
        case 9: return try operation(.remove, plain)
        case 10:
            if random.next(8) == 0 { return try GesChangeOperation(verb: .removeAll, typeName: "Flow", entry: nil, path: nil, operand: .nothing) }
            return try operation(.set, plain, nil, label("page"))
        default: return try operation(.set, plain, nil, label("x\(random.next(3))"))
        }
    }

    private func builder() throws -> GesHostBuilder {
        try GameEventScriptHost.makeBuilder().withHandleStorage(types["Flow"]!).withHandleStorage(types["Page"]!).withHandleStorage(types["Plain"]!).withHandleResolver(Objects(), for: types["Remote"]!)
    }

    private func program(_ script: String) throws -> GameEventScriptProgram {
        try GesProgramBuilder().importHandles(GesSchemaSet(parsing: Self.schemas), access: .writable, "Flow", "Page", "Plain").addScript(script).compile()
    }

    private func submit(_ host: GameEventScriptHost, _ operations: GesChangeOperation...) throws -> GesTransactionReason {
        let sink = Answers()
        transaction += 1
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations), sink: sink)
        _ = try host.runToCompletion()
        return try XCTUnwrap(sink.reasons.last)
    }

    private static func isInvalidOperation(_ call: () throws -> Void) -> Bool {
        do {
            try call()
            return false
        } catch GesApiError.invalidOperation {
            return true
        } catch {
            return false
        }
    }

    // The same sequence in both ports.
    private struct Generator {
        var state: UInt32

        mutating func next(_ bound: Int) -> Int64 {
            state ^= state << 13
            state ^= state >> 17
            state ^= state << 5
            return Int64(state % UInt32(bound))
        }
    }

    private struct DiskError: Error {}

    private final class Writer: GesCommitWriter {
        private(set) var calls = 0
        var onWrite: (GesStorageCommit) throws -> Void

        init(_ onWrite: @escaping (GesStorageCommit) throws -> Void = { _ in }) { self.onWrite = onWrite }

        func write(_ commit: GesStorageCommit) throws {
            calls += 1
            try onWrite(commit)
        }
    }

    private final class Answers: GesChangeAnswerSink, GesCompensationSink {
        var reasons: [GesTransactionReason] = []

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { reasons.append(answer.reason) }

        func compensationAnswered(_ request: GesCompensationRequest, reason: GesTransactionReason) { reasons.append(reason) }
    }

    private final class Listener: GesStoreListener {
        var calls = 0

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) { calls += 1 }
    }

    private final class Observer: GesRuntimeObserver {
        var errors: [String] = []
        var transactions = 0

        func runtimeError(_ diagnostic: GesDiagnostic) { errors.append(diagnostic.code) }

        func transactionCommitted(id: Int64, delta: Int64) { transactions += 1 }

        func transactionRejected(id: Int64, reason: GesTransactionReason) { transactions += 1 }
    }

    private final class Handler: GesNativeMessageHandler {
        var calls = 0

        func handle(_ message: GameEventScriptMessage, context: GesContext) { calls += 1 }
    }

    private final class Objects: GesHandleSource {
        var states: [GesHandle: GesValue] = [:]
        private(set) var commits = 0
        var onCommit: () throws -> Void = {}
        var onResolve: () throws -> Void = {}
        var onList: () throws -> Void = {}

        func resolve(_ call: GesHandleResolveCall) throws {
            try onResolve()
            if let state = states[call.handle.withoutVersion()] { try call.setState(state, version: .integer(1)) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? {
            try onList()
            return Array(states.keys)
        }

        func commit(_ changes: [GesHandleChange]) throws {
            try onCommit()
            commits += 1
            for change in changes { states[change.handle] = change.kind == .removed ? nil : change.state }
        }
    }
}
