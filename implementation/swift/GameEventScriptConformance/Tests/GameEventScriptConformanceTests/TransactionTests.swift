// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable @_spi(Compiler) import GameEventScriptRuntime

/// Host configuration of the storage (limit, log capacity, reset) has no Conformance transport, and the commit's
/// allocation behaviour needs a native measurement, as in the C# tests.
final class TransactionTests: XCTestCase {
    private static let declarations = """
        record :Wave as { origin: :Number default 0, direction: :Number default 1, speed: :Number default 0 }
        handle @Wave of :Wave with id :Number integer between 0 and 65535
        """

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.isNothingAt(0) ? "" : message.arguments.getAsText(0)) }
    }

    func testAStorageLimitRejectsAGrowingTransaction() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              let result be transaction { set @Wave(key as :Number).speed to 1 }
              emit Seen(reason: result.reason)
            }
            """,
            GameEventScriptHost.makeBuilder().withStorageLimit(100)
        )
        let seen = try subscribe(host)
        try send(host, 1)
        try send(host, 2)
        XCTAssertEqual(host.storageBytes, 2 * (try entry(host)))
        try send(host, 3)
        try send(host, 1)
        XCTAssertEqual(seen.seen, ["", "", "storageLimit", ""])
        XCTAssertEqual(host.storageBytes, host.storageBytes(of: "Wave"))
        XCTAssertEqual(host.lastTransactionId, 4)
    }

    func testTheProgramAndTheHostReportTheEntryBytesTheScriptReads() throws {
        let program = try GesProgramBuilder().addScript(
            """
            \(Self.declarations)
            on Go(key) {
              emit Seen(reason: @Wave[:entryBytes] as :Text)
            }
            """
        ).compile()
        let host = try GameEventScriptHost.makeBuilder().build()
        XCTAssertEqual(host.entryBytes(of: "Wave"), 0)
        _ = try host.load(program)
        _ = try host.startForTest()
        let seen = try subscribe(host)
        try send(host, 1)
        let bytes = try XCTUnwrap(Int64(seen.seen[0]))
        XCTAssertEqual(program.entryBytes(of: "Wave"), bytes)
        XCTAssertEqual(host.entryBytes(of: "Wave"), bytes)
        XCTAssertEqual(program.entryBytes(of: "Other"), 0)
        XCTAssertEqual(host.entryBytes(of: "Other"), 0)
        XCTAssertTrue(program.dump().contains(" entryBytes=" + String(bytes)))
    }

    func testResetClearsTheStoresAndRestartsTransactionIdsUnlessKept() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              transaction { set @Wave(key as :Number).speed to 1 }
            }
            """
        )
        try send(host, 1)
        try send(host, 2)
        let bytes = 2 * (try entry(host))
        try host.reset(keepStorage: true)
        XCTAssertEqual(host.lastTransactionId, 2)
        XCTAssertEqual(host.storageBytes, bytes)
        try host.reset()
        XCTAssertEqual(host.lastTransactionId, 0)
        XCTAssertEqual(host.storageBytes, 0)
    }

    // The idempotency window has no Conformance transport for 0, and Reset has none at all.
    func testAZeroWindowTurnsKeysOffButStillChecksThem() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              let result be transaction keyed by key { add 1 to @Wave(1).speed }
              emit Seen(reason: result.@id as :Text)
            }
            """,
            GameEventScriptHost.makeBuilder().withIdempotencyWindow(0)
        )
        let seen = try subscribe(host)
        try send(host, 7)
        try send(host, 7)
        XCTAssertEqual(seen.seen, ["1", "2"])

        XCTAssertTrue(try host.receive(.init(name: "Go", arguments: [.init(name: "key", value: .boolean(true))])))
        _ = try host.runToCompletion()
        XCTAssertEqual(seen.seen.count, 2)
        XCTAssertEqual(host.lastTransactionId, 2)
    }

    func testResetForgetsTheKeysEvenWhenItKeepsTheStores() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              let result be transaction keyed by key { add 1 to @Wave(1).speed }
              emit Seen(reason: result.@id as :Text)
            }
            """
        )
        let seen = try subscribe(host)
        try send(host, 7)
        try send(host, 7)
        try host.reset(keepStorage: true)
        XCTAssertEqual(try host.start().state, .ready)
        seen.seen.removeAll()
        try send(host, 7)
        XCTAssertEqual(seen.seen, ["2"])
    }

    func testEachTypeCountsItsRevisionsAcrossChangesRemovalsAndLoads() throws {
        // Revisions are not script-visible, so their counter is checked on the host's stores.
        let host = try start(
            """
            \(Self.declarations)
            handle @Tide of :Wave with id :Number integer between 0 and 65535
            on Set(key, speed) {
              transaction { set @Wave(key as :Number).speed to speed }
            }
            on Drop(key) {
              transaction { remove @Wave(key as :Number) }
            }
            on Ebb(key, speed) {
              transaction { set @Tide(key as :Number).speed to speed }
            }
            """
        )
        try send(host, "Set", 1, 5)
        try send(host, "Set", 2, 5)
        try send(host, "Set", 1, 6)
        try send(host, "Set", 1, 6)
        try send(host, "Ebb", 1, 5)
        XCTAssertEqual(revisions(host, "Wave"), [3, 2])
        XCTAssertEqual(revisions(host, "Tide"), [1])

        // A removal takes the next value, so the entry written again after it is newer than every earlier change.
        try send(host, "Drop", 2, 0)
        try send(host, "Set", 2, 5)
        XCTAssertEqual(revisions(host, "Wave"), [3, 5])

        // A load replaces the entries as one transaction whose writes continue the counter.
        XCTAssertTrue(try host.loadStores(":Store(@Wave)\n1: [speed: 7]\n", types: ["Wave"]).isCommitted)
        let loaded = revisions(host, "Wave")
        XCTAssertEqual(loaded.count, 1)
        XCTAssertGreaterThan(loaded.first ?? 0, 5)
        XCTAssertEqual(revisions(host, "Tide"), [1])
    }

    func testTheLogCapacityFollowsTheRuntimeLimit() throws {
        var limits = GesRuntimeLimits()
        limits.maxTransactionLog = 3
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              transaction { set @Wave(1).speed to key }
              emit Seen(reason: @Transaction[:count] as :Text)
            }
            """,
            GameEventScriptHost.makeBuilder().withRuntimeLimits(limits)
        )
        let seen = try subscribe(host)
        for key in 1...5 { try send(host, Int64(key)) }
        XCTAssertEqual(seen.seen, ["1", "2", "3", "3", "3"])
    }

    func testAHostReadsItsLogBeforeTheFirstTransactionAndAfterAReset() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              if key > 0 { transaction { set @Wave(1).speed to key } }
              emit Seen(reason: @Transaction[:count] as :Text)
              emit Seen(reason: @Transaction(1).status)
            }
            """
        )
        let seen = try subscribe(host)
        try send(host, 0)
        try host.reset()
        _ = try host.startForTest()
        try send(host, 0)
        try send(host, 1)
        try host.reset(keepStorage: true)
        _ = try host.startForTest()
        try send(host, 0)
        try host.reset()
        _ = try host.startForTest()
        try send(host, 0)
        try send(host, 1)
        XCTAssertEqual(seen.seen, ["0", "", "0", "", "1", "applied", "1", "applied", "0", "", "1", "applied"])
    }

    /// A host creates its log with its first transaction.
    func testAHostWithoutTransactionsAllocatesNoLog() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }

            func bytes(_ capacity: Int) throws -> UInt64 {
                var limits = GesRuntimeLimits()
                limits.maxTransactionLog = capacity
                let builder = GameEventScriptHost.makeBuilder().withRuntimeLimits(limits)
                for _ in 0..<10 { _ = try builder.build() }
                XCTAssertTrue(ges_allocation_begin())
                _ = try builder.build()
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                return sample.bytes
            }

            XCTAssertEqual(try bytes(1), try bytes(4096))
        #endif
    }

    func testANotANumberResultRejectsTheBlockAtItsPlace() throws {
        // Infinity minus Infinity is not a number: the block is rejected with #invalidMath at the field or the first List element
        // it happens at, and no verb of it takes effect.
        let host = try start(
            """
            record :Gauge as { level: :Number default 2, marks: :List(:Number) max 3 default [] }
            handle @Gauge of :Gauge with id :Number integer between 1 and 9
            on Go(key) {
              transaction {
                set @Gauge(1).level to 1 / 0
                append 5 to @Gauge(1).marks
                append 1 / 0 to @Gauge(1).marks
              }
              let field be transaction {
                set @Gauge(2).level to 7
                subtract 1 / 0 from @Gauge(1).level
              }
              let list be transaction { subtract 1 / 0 from @Gauge(1).marks }
              let written be transaction { set @Gauge(2).level to 0 / 0 }
              for t in [field, list, written] {
                emit Seen(reason: (t.reason as :Text) + " " + (failure of t.failure as :Text) + " " + (t.issues[1].entry as :Text) + " " + t.issues[1].path)
              }
              emit Seen(reason: (@Gauge(1).level as :Text) + " " + (@Gauge(1).marks as :Text) + " " + (@Gauge(2).level as :Text))
            }
            """
        )
        let seen = try subscribe(host)
        try send(host, 1)
        XCTAssertEqual(
            seen.seen,
            ["#failedValue #invalidMath @Gauge:1 level", "#failedValue #invalidMath @Gauge:1 marks[2]", "#failedValue #invalidMath @Gauge:2 level", "Infinity [5, Infinity] nothing"]
        )
    }

    // The store type hash covers the fields of a nested record, so Programs that order them differently cannot share a store.
    func testLoadRejectsAStoreWhoseNestedRecordHasOtherFields() throws {
        func program(_ field: String) throws -> GameEventScriptProgram {
            try GesProgramBuilder()
                .addScript(
                    """
                    record :Inner as { \(field): :Number default 0 }
                    record :Slot as { inner: :Inner }
                    handle @Slot of :Slot with id :Number integer between 0 and 9
                    on Go { transaction { remove @Slot(1) } }
                    """
                )
                .compile()
        }

        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(try program("a"))
        _ = try host.load(try program("a"))
        XCTAssertThrowsError(try host.load(try program("b"))) { error in XCTAssertEqual((error as? GesDynamicLinkError)?.diagnostic.code, GesDiagnosticCodes.linkMismatchedStoreType) }
    }

    func testLoadRejectsAnEntrySizeBelowTheKeyWithItsRoot() throws {
        // The validator knows only the part's own key; the root's 2 + 16 bytes are known once @Unit is linked.
        let program = try GesProgramBuilder()
            .addScript(
                """
                record :Unit as { name: :Text default "" }
                handle @Unit of :Unit with id :Text max 16
                record :Part as { mass: :Number default 1 }
                handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
                on Go(key) { transaction { set @Part(@Unit('a'), 3).mass to key } }
                """
            )
            .compile()
        var entries = program.bindings.entries
        let index = try XCTUnwrap(entries.firstIndex { $0.kind == .storeType && program.stringConstants[Int($0.name)] == "Part" })
        let source = entries[index]
        let layout = GesStoreTypeLayout.read(source.argumentNames)
        let forged = GesStoreTypeLayout(
            hash: layout.hash,
            stateName: layout.stateName,
            flags: layout.flags,
            rootName: layout.rootName,
            idMinimum: layout.idMinimum,
            idMaximum: layout.idMaximum,
            idMaxLength: layout.idMaxLength,
            partMinimum: layout.partMinimum,
            partMaximum: layout.partMaximum,
            partMaxLength: layout.partMaxLength,
            entryBytes: 8 + 8
        )
        entries[index] = GesBindingSegment.Entry(kind: source.kind, name: source.name, argumentNames: forged.write())
        let copy = GameEventScriptProgram(
            formatVersion: program.formatVersion,
            moduleName: program.moduleName,
            programVersion: program.metadata.programVersion,
            requiredRegisterCount: program.metadata.requiredRegisterCount,
            requiredCallStackDepth: program.metadata.requiredCallStackDepth,
            stringConstants: Array(program.stringConstants),
            uint16IndexLists: program.uint16IndexLists.map { Array($0) },
            bindings: entries,
            code: program.code.instructions,
            debugSymbols: nil,
            sourceMap: nil,
            sourceArchive: nil,
            buildMetadata: nil,
            opaqueSections: []
        )
        try copy.validate()

        let host = try GameEventScriptHost.makeBuilder().build()
        XCTAssertThrowsError(try host.load(copy)) { error in XCTAssertEqual((error as? GesDynamicLinkError)?.diagnostic.code, GesDiagnosticCodes.linkMismatchedStoreType) }
        _ = try host.load(program)
        _ = try host.startForTest()
    }

    func testPrintedDateAndTimeFieldsLoadBackEqual() throws {
        // A Program's record holds free values, which print in their constructor form.
        let host = try start(
            """
            record :Task as { due: :Date default :Date('2026-01-31'), span: :Duration }
            handle @Task of :Task with id :Number integer between 1 and 99
            on Go(key) {
              transaction {
                add :Duration('P1M') to @Task(key).due
                set @Task(key).span to 'P1DT2H'
              }
            }
            """
        )
        try send(host, 4)
        let printed = try host.printStores()
        XCTAssertEqual(printed, ":Store(@Task)\n4: [due: :Date(\"2026-02-28\"), span: :Duration(\"P1DT2H\")]\n")
        try host.reset()
        XCTAssertTrue(try host.loadStores(printed).isCommitted)
        XCTAssertEqual(try host.printStores(), printed)
    }

    private final class CountingWallClock: GesWallClock {
        private(set) var readings: Int64 = 0

        var unixMilliseconds: Int64 {
            defer { readings += 1 }
            return readings * 1_000
        }
    }

    func testTheHostReadsItsWallClockOncePerLogicalMessage() throws {
        let program = try GesProgramBuilder().withExternalTypeCatalog(GesHostLibrary.catalog()).addScript(
            """
            on Go(key) { emit Seen(reason: :host.now().iso) }
            on Go(key) { emit Seen(reason: :host.now().iso) }
            on Quiet(key) { emit Seen(reason: 'quiet') }
            """
        ).compile()

        func build(_ clock: any GesWallClock) throws -> GameEventScriptHost {
            let host = try GameEventScriptHost.makeBuilder().withExtensionRegistry(GesHostLibrary.extensions()).withWallClock(clock).build()
            _ = try host.load(program)
            return try host.startForTest()
        }

        // A clock that moves at each reading shows one reading per message that calls it, none for one that does not.
        let counting = CountingWallClock()
        var host = try build(counting)
        var seen = try subscribe(host)
        try send(host, 1)
        XCTAssertTrue(try host.receive(.init(name: "Quiet", arguments: [.init(name: "key", value: .integer(1))])))
        _ = try host.runToCompletion()
        try send(host, 2)
        XCTAssertEqual(counting.readings, 2)
        XCTAssertEqual(seen.seen, ["1970-01-01T00:00Z", "1970-01-01T00:00Z", "quiet", "1970-01-01T00:00:01Z", "1970-01-01T00:00:01Z"])

        // A virtual clock goes back when set; a reading outside the years 0001 to 9999 is nothing.
        let clock = GesVirtualWallClock(unixMilliseconds: 1_797_411_600_000)
        host = try build(clock)
        seen = try subscribe(host)
        try send(host, 1)
        clock.unixMilliseconds = -62_135_596_800_000
        try send(host, 2)
        clock.unixMilliseconds = -62_135_596_800_001
        try send(host, 3)
        XCTAssertEqual(seen.seen, ["2026-12-16T09:00Z", "2026-12-16T09:00Z", "0001-01-01T00:00Z", "0001-01-01T00:00Z", "", ""])
        // Later than 2026-01-01 and earlier than 2100-01-01.
        XCTAssertGreaterThan(GesSystemWallClock().unixMilliseconds, 1_767_225_600_000)
        XCTAssertLessThan(GesSystemWallClock().unixMilliseconds, 4_102_444_800_000)
    }

    func testPrintedStoresLoadBackEqual() throws {
        // Keys with and without a part, defaults left out, a computed field never written.
        let host = try start(
            """
            record :Unit as { name: :Text default "", tags: :List(:Text) max 2 default [], label: :Text computed by name + '!' }
            handle @Unit of :Unit with id :Text max 16
            record :Part as { mass: :Number default 1 }
            handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
            on Go(key) {
              transaction {
                set @Unit('drone.a').name to 'A'
                append 'x' to @Unit('7').tags
                set @Part(@Unit('drone.a'), 3).mass to 2.5
                set @Part(@Unit('7'), 0).mass to key
                set @Part(@Unit('7'), 1).mass to 1
              }
            }
            """
        )
        try send(host, 4)
        let printed = try host.printStores()
        XCTAssertEqual(
            printed,
            """
            :Store(@Part, @Unit)
            @Part {
              '7'/0: [mass: 4]
              '7'/1: [:]
              drone.a/3: [mass: 2.5]
            }
            @Unit {
              '7': [tags: ["x"]]
              drone.a: [name: "A"]
            }

            """
        )
        XCTAssertEqual(
            try host.printStores(["Unit", "Part"]),
            ":Store(@Unit, @Part)\n@Unit {\n  '7': [tags: [\"x\"]]\n  drone.a: [name: \"A\"]\n}\n@Part {\n  '7'/0: [mass: 4]\n  '7'/1: [:]\n  drone.a/3: [mass: 2.5]\n}\n"
        )
        XCTAssertEqual(try host.printStores(["Unit"]), ":Store(@Unit)\n'7': [tags: [\"x\"]]\ndrone.a: [name: \"A\"]\n")
        try host.reset()
        XCTAssertEqual(try host.printStores(), ":Store(@Part, @Unit)\n")
        XCTAssertTrue(try host.loadStores(printed).isCommitted)
        XCTAssertEqual(try host.printStores(), printed)
        for types in [["Missing"], ["Transaction"], ["Unit", "Unit"]] {
            XCTAssertThrowsError(try host.printStores(types)) { error in
                guard case GesApiError.invalidArgument = error else { return XCTFail("\(types): \(error)") }
            }
        }
    }

    func testAVerbOutsideOfABlockLeavesNothingBehind() throws {
        // No compiler writes such a Program, and the validator accepts it (specs/Bytecode.md#transactions).
        let type = try XCTUnwrap(
            GesSchemaSet(
                parsing: """
                    schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5 }
                    schema :Flow as { card: :Card optional }
                    handle @Flow of :Flow with id :Number integer between 0 and 9
                    """
            ).handleTypes.first { $0.name == "Flow" }
        )
        var bytes = try GesProgramBuilder().withHandleTypes([type], access: .writable).addScript(
            """
            on Go(flow as @Flow) {
              transaction { set flow.card.bio to 'lost' }
            }
            on Next(flow as @Flow) {
              transaction { add 1 to flow.card.points }
              emit Seen(reason: flow.card as :Text)
            }
            """
        ).compile(options: .init(debugInfo: [])).encode()
        for opcode in [GesBytecodeOpCode.transactionBegin, .transactionCommit] {
            let row = [UInt8(opcode.rawValue)] + [UInt8](repeating: 0, count: 15)
            let at = try XCTUnwrap((0...(bytes.count - 16)).first { Array(bytes[$0..<($0 + 16)]) == row })
            bytes[at] = UInt8(GesBytecodeOpCode.nop.rawValue)
        }

        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        _ = try host.load(try GesProgramReader.read(bytes))
        _ = try host.startForTest()
        let seen = try subscribe(host)
        let flow = try GesMessageArgument(name: "flow", value: .handle(try GesHandle(typeName: "Flow", id: .integer(1))))
        XCTAssertTrue(try host.receive(.init(name: "Go", arguments: [flow])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(host.lastTransactionId, 0)
        XCTAssertTrue(try host.receive(.init(name: "Next", arguments: [flow])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(seen.seen, [":Record(\"Card\", [points: 6])"])
    }

    func testCommittingAnExistingEntryHasNoPerTransactionAllocation() throws {
        // The handles are built once: making a handle value allocates it, the block and its commit must not.
        var limits = GesRuntimeLimits()
        limits.maxExecutionSteps = 0
        limits.maxLoopIterations = 0
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              let first be @Wave(1)
              let second be @Wave(2)
              for step in (from 1 to key) as :Range {
                transaction {
                  add 1 to first.speed
                  scale second.direction by 1
                }
              }
            }
            """,
            GameEventScriptHost.makeBuilder().withRuntimeLimits(limits)
        )
        try assertNoPerTransactionAllocation(host)
    }

    func testAWatcherOnAnotherEntryAddsNoPerTransactionAllocation() throws {
        // A watcher on @Wave(3) must not make commits of other entries allocate: the commit only looks up watchers.
        var limits = GesRuntimeLimits()
        limits.maxExecutionSteps = 0
        limits.maxLoopIterations = 0
        let host = try start(
            """
            \(Self.declarations)
            on Watch() {
              emit on every change of @Wave(3) named 'w' Seen(reason: "changed")
            }
            on Go(key) {
              let first be @Wave(1)
              for step in (from 1 to key) as :Range {
                transaction { add 1 to first.speed }
              }
            }
            """,
            GameEventScriptHost.makeBuilder().withRuntimeLimits(limits)
        )
        XCTAssertTrue(try host.receive(.init(name: "Watch", arguments: [])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        try assertNoPerTransactionAllocation(host)
    }

    // Measures one warmed run of 16 and of 1024 transactions: more transactions must not request more heap bytes.
    private func assertNoPerTransactionAllocation(_ host: GameEventScriptHost) throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }

            func measure(_ iterations: Int64) throws -> UInt64 {
                for _ in 0..<10 { try send(host, iterations) }
                XCTAssertTrue(ges_allocation_begin())
                try send(host, iterations)
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                return sample.bytes
            }

            let small = try measure(16)
            let large = try measure(1024)
            XCTAssertEqual(small, large, "Additional transactions on existing entries must not allocate additional heap storage.")
        #endif
    }

    // Whether a block is open between frames has no Conformance transport, nor has a reset with its storage kept; the frames'
    // steps and the limit are cases of runtime/transaction-frames.md.
    func testAFrameNeverEndsInsideABlock() throws {
        let source = """
            \(Self.declarations)
            on Go(key) {
              transaction keyed by key {
                add 1 to @Wave(2).speed
                add 1 to @Wave(3).speed
              }
              emit Seen(reason: (@Wave(2).speed * 10 + @Wave(3).speed) as :Text)
            }
            """
        let second = try GameEventScriptMessage(name: "Go", arguments: [.init(name: "key", value: .integer(2))])
        let whole = try start(source)
        try send(whole, 1)
        XCTAssertTrue(try whole.receive(second))
        let steps = try whole.runToCompletion().executedOpcodes
        var overruns = 0
        for budget in 1...steps + 1 {
            let host = try start(source)
            try send(host, 1)
            XCTAssertTrue(try host.receive(second))
            var executed = 0
            var state = GesExecutionState.paused
            while state == .paused {
                let frame = try host.executeFrame(opcodeBudget: budget)
                XCTAssertFalse(host.storage.inBlock, "budget \(budget)")
                if frame.executedOpcodes > budget { overruns += 1 }
                executed += frame.executedOpcodes
                state = frame.state
            }
            XCTAssertEqual(state, .completed)
            XCTAssertEqual(executed, steps, "budget \(budget)")

            // A reset between two frames finds the transaction whole or not begun.
            for keepStorage in [true, false] {
                let host = try start(source)
                let seen = try subscribe(host)
                try send(host, 1)
                let before = try host.printStores()
                XCTAssertTrue(try host.receive(second))
                _ = try host.executeFrame(opcodeBudget: budget)
                let committed = host.lastTransactionId == 2
                try host.reset(keepStorage: keepStorage)
                let printed = try host.printStores()
                if keepStorage { XCTAssertEqual(before == printed, !committed, "budget \(budget)") }
                _ = try host.loadStores(printed)
                _ = try host.startForTest()
                seen.seen.removeAll()
                try send(host, 2)
                let speed = !keepStorage ? 1 : committed ? 3 : 2
                XCTAssertEqual(seen.seen, ["\(speed)\(speed)"], "budget \(budget)")
            }
        }
        XCTAssertGreaterThan(overruns, 5)
    }

    private func start(_ source: String, _ builder: GesHostBuilder = GameEventScriptHost.makeBuilder()) throws -> GameEventScriptHost {
        let program = try GesProgramBuilder().addScript(source).compile()
        let host = try builder.build()
        _ = try host.load(program)
        return try host.startForTest()
    }

    private func subscribe(_ host: GameEventScriptHost) throws -> SeenHandler {
        let handler = SeenHandler()
        _ = try host.subscribe(.init(name: "Seen", parameters: ["reason"]), handler: handler)
        return handler
    }

    private func send(_ host: GameEventScriptHost, _ key: Int64) throws {
        XCTAssertTrue(try host.receive(.init(name: "Go", arguments: [.init(name: "key", value: .integer(key))])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
    }

    private func send(_ host: GameEventScriptHost, _ name: String, _ key: Int64, _ speed: Int64) throws {
        var arguments: [GesMessageArgument] = [try .init(name: "key", value: .integer(key))]
        if name != "Drop" { arguments.append(try .init(name: "speed", value: .integer(speed))) }
        XCTAssertTrue(try host.receive(.init(name: name, arguments: arguments)))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
    }

    // The revisions of a store's entries in key order.
    private func revisions(_ host: GameEventScriptHost, _ type: String) -> [Int64] {
        let store = host.storage.store(type)!
        return (0..<store.count).map { store.revision($0) }
    }

    // The logical bytes of one @Wave entry, as the script reads them.
    private func entry(_ host: GameEventScriptHost) throws -> Int64 { host.storageBytes(of: "Wave") / Int64(max(1, try host.snapshotStores()[0].count)) }
}
