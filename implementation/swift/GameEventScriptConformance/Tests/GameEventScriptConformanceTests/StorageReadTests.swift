// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// Reading a host's own storage from native code (specs/HostRuntime.md#reading-the-storage): the resolver a connection owns a
/// stored type with, the reads of one entry and of a type or a root's parts, several store listeners and what a reset tells
/// them. The API and allocation details have no Conformance transport. An iteration that goes on after a change traps, which
/// a test cannot observe; the C# tests check that its counterpart throws. Mirrors the C# tests (GesStorageReadTests).
final class StorageReadTests: XCTestCase {
    private static let schemas = """
        schema :Step as { title: :Text max 16, done: :Boolean default false }
        schema :Workflow as {
          name: :Text max 16
          steps: :List(:Step) max 4 default []
          stepCount: :Number computed by steps[:count]
        }
        schema :Profile as { label: :Text max 16 }
        schema :PageQuery as { tags: :List(:Text max 8) max 4, page: :Number integer between 1 and 99 default 1 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 999 versioned by revision
        handle @Profile of :Profile with id :Text max 16
        handle @Task of :Profile attached to @Workflow with part :Number integer between 1 and 9
        handle @ResultPage of :Profile with id :PageQuery
        handle @Remote of :Profile with id :Number integer between 0 and 9
        """

    private static func type(_ name: String) throws -> GesHandleType {
        try XCTUnwrap(try GesSchemaSet(parsing: schemas).handleTypes.first { $0.name == name })
    }

    private static func workflow(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Workflow", id: .integer(id)) }

    private static func profile(_ id: String) throws -> GesHandle { try GesHandle(typeName: "Profile", id: .text(id)) }

    private static func task(_ root: Int64, _ part: Int64) throws -> GesHandle { try GesHandle(typeName: "Task", attachedTo: workflow(root), part: .integer(part)) }

    private static func flow(_ name: String, _ steps: String...) -> GesValue {
        .record(typeName: "Workflow", [("name", .text(name)), ("steps", .list(steps.map { .record(typeName: "Step", [("title", .text($0))]) }))])
    }

    private static func label(_ text: String) -> GesValue { .record(typeName: "Profile", [("label", .text(text))]) }

    private static func text(_ entry: GesStoredEntry?, _ field: String = "label") -> String { entry?.state.asMap?.get(field)?.asText ?? "none" }

    private var types: [String: GesHandleType] = [:]

    private func host(_ configure: (GesHostBuilder) throws -> Void = { _ in }) throws -> GameEventScriptHost {
        let set = try GesSchemaSet(parsing: Self.schemas)
        for type in set.handleTypes { types[type.name] = type }
        let builder = GameEventScriptHost.makeBuilder()
        for name in ["Workflow", "Profile", "Task", "ResultPage"] { try builder.withHandleStorage(types[name]!) }
        try builder.withHandleResolver(Missing(), for: types["Remote"]!)
        try configure(builder)
        return try builder.build().startForTest()
    }

    private var transaction: Int64 = 0

    private func submit(_ host: GameEventScriptHost, _ operations: GesChangeOperation...) throws -> GesTransactionReason {
        let sink = Answers()
        transaction += 1
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations), sink: sink)
        _ = try host.runToCompletion()
        return try XCTUnwrap(sink.last)
    }

    private func set(_ entry: GesHandle, _ state: GesValue) throws -> GesChangeOperation {
        try GesChangeOperation(verb: .set, typeName: entry.typeName, entry: entry, path: nil, operand: state)
    }

    private func versioned(_ handle: GesHandle, _ version: Int64) throws -> String { try handle.withVersion(.integer(version)).description }

    func testTheStorageResolverIsOneAuthoritativeObjectPerStoredType() throws {
        let host = try host()
        let resolver = try host.storageResolver(types["Workflow"]!)
        XCTAssertTrue(resolver as AnyObject === (try host.storageResolver(types["Workflow"]!)) as AnyObject)
        XCTAssertFalse(resolver as AnyObject === (try host.storageResolver(types["Profile"]!)) as AnyObject)
        XCTAssertEqual(resolver.authority, .authoritative)
        XCTAssertThrowsError(try host.storageResolver(types["Remote"]!))
        let foreign = try XCTUnwrap(try GesSchemaSet(parsing: "schema :S as { a: :Text max 2 }\nhandle @Other of :S with id :Number integer between 0 and 9").handleTypes.first)
        XCTAssertThrowsError(try host.storageResolver(foreign))

        XCTAssertEqual(
            try submit(
                host,
                set(Self.workflow(2), Self.flow("two")),
                set(Self.workflow(1), Self.flow("one", "a")),
                set(Self.task(2, 1), Self.label("x")),
                set(Self.task(1, 2), Self.label("y")),
                set(Self.task(1, 1), Self.label("z"))
            ),
            GesTransactionReason.none
        )
        XCTAssertEqual(try resolver.handles(root: nil)?.map(\.description), ["@Workflow:1", "@Workflow:2"])
        let tasks = try host.storageResolver(types["Task"]!)
        XCTAssertEqual(try tasks.handles(root: Self.workflow(1))?.map(\.description), [try Self.task(1, 1).description, try Self.task(1, 2).description])
        XCTAssertEqual(try tasks.handles(root: Self.workflow(2))?.map(\.description), [try Self.task(2, 1).description])
        XCTAssertEqual(try tasks.handles(root: Self.workflow(3))?.count, 0)
        var enumeration = try XCTUnwrap(try tasks.enumerate(root: Self.workflow(1)))
        var enumerated: [String] = []
        while let entry = try enumeration.next() { enumerated.append(entry.handle.description) }
        XCTAssertEqual(enumerated, [try versioned(Self.task(1, 1), 3), try versioned(Self.task(1, 2), 2)])

        // A resolve answers the committed state with its revision; the host reads it unchecked as a script does.
        let call = GesHandleResolveCall(handle: try Self.workflow(1), handleType: types["Workflow"]!)
        try resolver.resolve(call)
        XCTAssertEqual(call.answer, .state)
        XCTAssertEqual(try host.storedState(Self.workflow(1))?.state.payloadIdentity, call.record.payloadIdentity)
        // Every call gets the same answer object until the entry changes, so a network checks, encodes and hashes it once for
        // all its connections (specs/Network.md#push-work).
        let other = GesHandleResolveCall(handle: try Self.workflow(1), handleType: types["Workflow"]!)
        try resolver.resolve(other)
        XCTAssertEqual(call.record.payloadIdentity, other.record.payloadIdentity)
    }

    func testStoredStateGivesTheCommittedRecordWithComputedFieldsWithoutCopying() throws {
        let host = try host()
        XCTAssertNil(try host.storedState(Self.workflow(1)))
        XCTAssertEqual(try submit(host, set(Self.workflow(1), Self.flow("one", "a", "b"))), GesTransactionReason.none)
        let entry = try XCTUnwrap(try host.storedState(Self.workflow(1)))
        XCTAssertEqual(entry.handle.description, "@Workflow:1~1")
        XCTAssertEqual(entry.state.asMap?.get("stepCount")?.asInteger, 2)
        let again = try XCTUnwrap(try host.storedState(Self.workflow(1).withVersion(.integer(7))))
        XCTAssertEqual(entry.state.payloadIdentity, again.state.payloadIdentity)
        XCTAssertTrue(entry.handle === again.handle)
        // What a script reads with `as :Workflow`.
        let program = try GesProgramBuilder().importHandles(GesSchemaSet(parsing: Self.schemas), access: .writable, "Workflow")
            .addScript("module main\non Look(flow as @Workflow) { emit Seen(state: flow as :Workflow) }").compile()
        _ = try host.load(program)
        let seen = Seen()
        _ = try host.subscribe(.init(name: "Seen", parameters: ["state"]), handler: seen)
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Look", arguments: [.init(name: "flow", value: .handle(Self.workflow(1)))])))
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.values, [entry.state])

        XCTAssertEqual(
            try submit(host, GesChangeOperation(verb: .set, typeName: "Workflow", entry: Self.workflow(1), path: "steps[1].done", operand: .boolean(true))),
            GesTransactionReason.none
        )
        let changed = try XCTUnwrap(try host.storedState(Self.workflow(1)))
        XCTAssertNotEqual(entry.state.payloadIdentity, changed.state.payloadIdentity)
        XCTAssertEqual(changed.handle.description, "@Workflow:1~2")
        XCTAssertEqual(try submit(host, set(Self.profile("a"), Self.label("A"))), GesTransactionReason.none)
        XCTAssertEqual(try host.storedState(Self.profile("a"))?.handle.description, try Self.profile("a").description)
        XCTAssertThrowsError(try host.storedState(GesHandle(typeName: "Remote", id: .integer(1))))
    }

    func testAnIdOfSeveralValuesReadsByItsCanonicalTextOnly() throws {
        let host = try host()
        let page = try types["ResultPage"]!.handle(.record(typeName: "PageQuery", [("tags", .list([.text("b"), .text("a")]))]))
        XCTAssertEqual(try submit(host, set(page, Self.label("first"))), GesTransactionReason.none)
        XCTAssertEqual(Self.text(try host.storedState(page)), "first")
        XCTAssertEqual(try host.storedEntries(types["ResultPage"]!).map(\.handle.description), [page.description])
        let spelled = try GesHandle(typeName: "ResultPage", id: .text("{\"page\":1,\"tags\":[\"a\",\"b\"]}"))
        XCTAssertNotEqual(page.description, spelled.description)
        XCTAssertNil(try host.storedState(spelled))
    }

    func testStoredEntriesReadAStoreOrThePartsOfOneRootInKeyOrder() throws {
        let host = try host()
        XCTAssertEqual(
            try submit(
                host,
                set(Self.workflow(2), Self.flow("two")),
                set(Self.workflow(1), Self.flow("one")),
                set(Self.task(2, 1), Self.label("x")),
                set(Self.task(1, 2), Self.label("y")),
                set(Self.task(1, 1), Self.label("z"))
            ),
            GesTransactionReason.none
        )
        XCTAssertEqual(try host.storedEntries(types["Workflow"]!).map(\.handle.description), ["@Workflow:1~2", "@Workflow:2~1"])
        XCTAssertEqual(try host.storedEntries(types["Task"]!, root: Self.workflow(1)).map { Self.text($0) }, ["z", "y"])
        XCTAssertEqual(try host.storedEntries(types["Task"]!, root: Self.workflow(2)).map(\.handle.description), [try versioned(Self.task(2, 1), 1)])
        XCTAssertEqual(Array(try host.storedEntries(types["Task"]!, root: Self.workflow(5))).count, 0)
        XCTAssertThrowsError(try host.storedEntries(types["Remote"]!))

        // A commit of another type leaves an iteration valid; an Array keeps the entries across a change.
        var entries = try host.storedEntries(types["Workflow"]!).makeIterator()
        XCTAssertNotNil(entries.next())
        XCTAssertEqual(try submit(host, set(Self.profile("b"), Self.label("B"))), GesTransactionReason.none)
        XCTAssertNotNil(entries.next())
        XCTAssertNil(entries.next())
        let kept = Array(try host.storedEntries(types["Workflow"]!))
        XCTAssertEqual(try submit(host, set(Self.workflow(3), Self.flow("three"))), GesTransactionReason.none)
        XCTAssertEqual(kept.map(\.handle.description), ["@Workflow:1~2", "@Workflow:2~1"])
    }

    func testAReadDuringAnOpenRequestSeesTheStateBeforeIt() throws {
        var reads: [String] = []
        weak var built: GameEventScriptHost?
        let host = try host { try $0.withChangeValidator(Validator { reads.append(Self.text(try built?.storedState(Self.profile("a")))) }, for: "Profile") }
        built = host
        XCTAssertEqual(try submit(host, set(Self.profile("a"), Self.label("A"))), GesTransactionReason.none)
        XCTAssertEqual(try submit(host, set(Self.profile("a"), Self.label("B"))), GesTransactionReason.none)
        XCTAssertEqual(reads, ["none", "A"])
        XCTAssertEqual(Self.text(try host.storedState(Self.profile("a"))), "B")
    }

    func testSeveralListenersHearEachCommitInRegistrationOrder() throws {
        let heard = Heard()
        weak var built: GameEventScriptHost?
        let failing = Listener(heard, "first", fails: true)
        // A listener sees the whole commit, the other type of the request included.
        let second = Listener(heard, "second") { Self.text(try built?.storedState(Self.profile("a"))) }
        let errors = Errors()
        let host = try host { try $0.withStoreListener(failing, for: "Workflow").withStoreListener(second, for: "Workflow").withRuntimeObserver(errors) }
        built = host
        XCTAssertEqual(try submit(host, set(Self.workflow(1), Self.flow("one")), set(Self.profile("a"), Self.label("A"))), GesTransactionReason.none)
        XCTAssertEqual(heard.lines, ["first Workflow +@Workflow:1", "second Workflow +@Workflow:1 A"])
        XCTAssertEqual(errors.codes, [GesDiagnosticCodes.runtimeStoreListenerFailure])
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withStoreListener(second, for: "Workflow").withStoreListener(second, for: "Workflow"))
        _ = try GameEventScriptHost.makeBuilder().withStoreListener(second, for: "Workflow").withStoreListener(second, for: "Profile")
    }

    func testAResetWithoutTheStorageTellsTheListenersTheEntriesAreGone() throws {
        let heard = Heard()
        let listener = Listener(heard, "l")
        let host = try host { try $0.withStoreListener(listener, for: "Workflow").withStoreListener(listener, for: "Task").withStoreListener(listener, for: "Profile") }
        let resolver = try host.storageResolver(types["Workflow"]!)
        XCTAssertEqual(
            try submit(host, set(Self.workflow(2), Self.flow("two")), set(Self.workflow(1), Self.flow("one")), set(Self.task(1, 1), Self.label("z"))),
            GesTransactionReason.none
        )
        heard.lines = []

        try host.reset(keepStorage: true)
        XCTAssertEqual(heard.lines, [])
        _ = try host.startForTest()
        XCTAssertEqual(try resolver.handles(root: nil)?.count, 2)

        try host.reset()
        // The empty Profile store is not reported; the others in the order of their type names.
        XCTAssertEqual(heard.lines, ["l Task -" + (try Self.task(1, 1).description), "l Workflow -@Workflow:1 -@Workflow:2"])
        XCTAssertTrue(resolver as AnyObject === (try host.storageResolver(types["Workflow"]!)) as AnyObject)
        XCTAssertEqual(try resolver.handles(root: nil)?.count, 0)
        _ = try host.startForTest()
        heard.lines = []

        // The revision counter goes on, and a load is one commit.
        XCTAssertEqual(try submit(host, set(Self.workflow(1), Self.flow("one"))), GesTransactionReason.none)
        XCTAssertEqual(try host.storedState(Self.workflow(1))?.handle.description, "@Workflow:1~3")
        heard.lines = []
        XCTAssertTrue(try host.loadStores(":Store(@Workflow)\n2: [name: 'two']\n").isCommitted)
        XCTAssertEqual(heard.lines, ["l Workflow +@Workflow:2 -@Workflow:1"])
    }

    func testARepeatedReadOfOneEntryAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let host = try host()
            XCTAssertEqual(try submit(host, set(Self.workflow(1), Self.flow("one", "a", "b")), set(Self.profile("a"), Self.label("A"))), GesTransactionReason.none)
            let workflow = try Self.workflow(1)
            let profile = try Self.profile("a")
            var sum = 0

            func read() throws {
                for _ in 0..<1000 {
                    sum += try host.storedState(workflow)?.state.asMap?.length ?? 0
                    sum += try host.storedState(profile)?.state.asMap?.length ?? 0
                }
            }

            try read()
            XCTAssertTrue(ges_allocation_begin())
            try read()
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            AllocationBounds.check(Double(sample.allocations), 0, "Reading a committed entry again must not allocate.")
            XCTAssertGreaterThan(sum, 0)
        #endif
    }

    private final class Answers: GesChangeAnswerSink {
        var last: GesTransactionReason?

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { last = answer.reason }
    }

    private final class Missing: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }
    }

    private final class Validator: GesChangeValidator {
        let read: () throws -> Void

        init(_ read: @escaping () throws -> Void) { self.read = read }

        func validate(_ typeName: String, request: GesChangeRequest) throws -> GesChangeDecision? {
            try read()
            return .accept
        }
    }

    private final class Heard {
        var lines: [String] = []
    }

    private struct Fails: Error {}

    private final class Listener: GesStoreListener {
        let heard: Heard
        let name: String
        let fails: Bool
        let read: (() throws -> String)?

        init(_ heard: Heard, _ name: String, fails: Bool = false, read: (() throws -> String)? = nil) {
            self.heard = heard
            self.name = name
            self.fails = fails
            self.read = read
        }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
            let line =
                "\(name) \(typeName)" + created.map { " +\($0)" }.joined() + changed.map { " ~\($0)" }.joined() + removed.map { " -\($0)" }.joined()
            heard.lines.append(try read.map { line + " " + (try $0()) } ?? line)
            if fails { throw Fails() }
        }
    }

    private final class Seen: GesNativeMessageHandler {
        var values: [GesValue] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { values.append(message.arguments[0]) }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }
}
